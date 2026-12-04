using System.IO;
using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Win32;
namespace NutritionDiary.Wpf;
public sealed class CatalogUpdateDialog : Window
{
    readonly string catalog;
    readonly CheckBox usda=new(){Content="USDA FoodData Central",Margin=new Thickness(0,4,0,1)};
    readonly CheckBox cnf=new(){Content="Health Canada — Canadian Nutrient File",Margin=new Thickness(0,4,0,1)};
    readonly CheckBox cofid = new() { Content = "UK CoFID 2021 — Composition of Foods Integrated Dataset", Margin = new Thickness(0, 4, 0, 1) };
    readonly CheckBox afcd = new() { Content = "Australia AFCD — Australian Food Composition Database (Release 3)", Margin = new Thickness(0, 4, 0, 1) };
    readonly CheckBox off=new(){Content="Open Food Facts — Canada & US (optional; large global download)",Margin=new Thickness(0,4,0,1)};
    readonly CheckBox refresh=new(){Content="Allow manual refresh / repair of installed databases",Margin=new Thickness(0,5,0,2)};
    readonly CheckBox automatic=new(){Content="Automatically check for new releases while CalorieContext is open",Margin=new Thickness(0,5,0,2)};
    readonly TextBlock installedHint=new(){TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,0,0,5)};
    readonly Dictionary<string,TextBlock> details=new();
    readonly (string Key, CheckBox Box)[] sources;
    Dictionary<string,string> installed=new(StringComparer.Ordinal);
    Dictionary<string,long> counts=new();
    ReleaseSettings settings;
    bool sourceStatusKnown,initializing=true;
    readonly TextBox output=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,AcceptsReturn=true,MinHeight=70};
    readonly TextBlock fileLabel=new(){Text="No restaurant CSV selected",TextWrapping=TextWrapping.Wrap};
    readonly Button start=new(){Content="Install selected sources",MinWidth=155}, close=new(){Content="Close"}, choose=new(){Content="Choose restaurant CSV…"}, check=new(){Content="Check for updates"};
    readonly Button productImport = new() { Content = "Import USDA ingredients and product details from ZIP…" };
    readonly Button nutrientImport = new() { Content = "Import USDA nutrient values from ZIP…" };
    readonly Button cancel=new(){Content="Cancel",IsEnabled=false};
    readonly ProgressBar progressBar=new(){Minimum=0,Maximum=100,Height=14,Margin=new Thickness(0,5,0,4)};
    readonly TextBlock phase=new(){Text="Ready",TextWrapping=TextWrapping.Wrap};
    CancellationTokenSource? cancellation;
    string? restaurant; bool running;
    public string Summary{get;private set;}="No download run.";
    public CatalogUpdateDialog(Window owner,string path)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        Owner=owner;catalog=path;settings=CatalogReleaseManager.Load(catalog);
        Title="CalorieContext — Food Database Manager";Width=790;Height=790;MinWidth=650;MinHeight=570;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel{Margin=new Thickness(16)};Content=panel;
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);buttons.Children.Add(check);buttons.Children.Add(start);buttons.Children.Add(cancel);buttons.Children.Add(close);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};panel.Children.Add(scroll);var top=new StackPanel();scroll.Content=top;
        top.Children.Add(new TextBlock{Text="Food Database Manager",FontSize=23,FontWeight=FontWeights.SemiBold});
        top.Children.Add(new TextBlock{Text="Check published releases without downloading food archives. Install only after selecting sources. Existing diary data is not modified. Allow at least 10 GB free for USDA and more for Open Food Facts.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,8)});
        sources = [("USDA", usda), ("Health Canada", cnf), ("UK CoFID", cofid), (Food.AfcdSource, afcd), ("Open Food Facts", off)];
        foreach(var (key,box) in sources){
            var card=new Border{CornerRadius=new CornerRadius(4),Padding=new Thickness(8,3,8,5),Margin=new Thickness(0,0,0,5)};
            card.SetResourceReference(Border.BackgroundProperty,"DetailBackground");
            var group=new StackPanel();card.Child=group;group.Children.Add(box);var label=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(18,0,0,0)};details[key]=label;group.Children.Add(label);
            if (key == Food.AfcdSource)
            {
                var licence = HealthGuidanceView.ReferenceLink(new HealthReference(
                    "Food Standards Australia New Zealand · AFCD data licence", CatalogUpdater.AfcdLicenceUrl));
                licence.FontSize = 12;
                licence.Margin = new Thickness(18, 2, 0, 0);
                group.Children.Add(licence);
            }
            top.Children.Add(card);
        }
        automatic.IsChecked=settings.Automatic;top.Children.Add(automatic);
        var schedule=new TextBlock{Text="USDA: weekly. Health Canada: monthly. AFCD, CoFID, and Open Food Facts use manual refresh. Checks run while CalorieContext is open.",TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(0,0,0,4)};
        schedule.SetResourceReference(TextBlock.ForegroundProperty,"MutedText");
        top.Children.Add(schedule);
        top.Children.Add(refresh);top.Children.Add(installedHint);
        top.Children.Add(new TextBlock { Text = "UK CoFID 2021 contains public sector information licensed under the Open Government Licence v3.0.", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        top.Children.Add(new TextBlock{Text="Open Food Facts is optional and unchecked by default. Community data, ODbL licence; review redistribution obligations before sharing a combined catalog.",TextWrapping=TextWrapping.Wrap,FontSize=12});
        var files=new WrapPanel();files.Children.Add(choose);files.Children.Add(fileLabel);top.Children.Add(files);
        top.Children.Add(productImport);
        top.Children.Add(new TextBlock { Text = "Use the saved ZIP for your installed USDA release to add ingredient lists and product IDs. New USDA installs and refreshes include these automatically.", TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        top.Children.Add(nutrientImport);
        top.Children.Add(new TextBlock { Text = "Add reported potassium, phosphorus and added sugars to matching USDA foods from a saved CSV ZIP. A full USDA install or refresh also includes these values.", TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        productImport.Click += async (_, _) => await ImportUsdaSupplementAsync(nutrients: false);
        nutrientImport.Click += async (_, _) => await ImportUsdaSupplementAsync(nutrients: true);
        top.Children.Add(phase);top.Children.Add(progressBar);output.Height=140;top.Children.Add(output);
        choose.Click+=(_,_)=>{var d=new OpenFileDialog{Filter="Restaurant nutrition CSV (*.csv)|*.csv"};if(d.ShowDialog(this)==true){restaurant=d.FileName;fileLabel.Text=Path.GetFileName(restaurant);}};
        start.Click+=Start_Click;check.Click+=Check_Click;close.Click+=(_,_)=>Close();cancel.Click+=(_,_)=>RequestCancel();Closing+=(_,e)=>{if(running){e.Cancel=true;RequestCancel();}};
        refresh.Checked+=(_,_)=>ApplySourceState();refresh.Unchecked+=(_,_)=>ApplySourceState();
        automatic.Checked+=(_,_)=>SavePreference();automatic.Unchecked+=(_,_)=>SavePreference();
        ReadSourceState();initializing=false;
    }
    void SavePreference(){if(initializing)return;settings.Automatic=automatic.IsChecked==true;SaveSettings();}
    void SaveSettings(){try{CatalogReleaseManager.Save(catalog,settings);}catch(Exception ex){Append("Could not save check settings: "+ex.Message);}}
    void ReadSourceState()
    {
        try{installed=CatalogUpdater.InstalledSources(catalog);counts=CatalogReleaseManager.Counts(catalog,installed);sourceStatusKnown=true;}
        catch(Exception ex){sourceStatusKnown=false;installedHint.Text="Cannot verify installed sources. Updates disabled. "+ex.Message;}
        ApplySourceState();
    }
    ReleaseStatus? Current(string key)=>settings.Results.TryGetValue(key,out var r)&&r.Installed==installed.GetValueOrDefault(key)?r:null;
    void ApplySourceState()
    {
        bool allow=refresh.IsChecked==true;
        foreach(var (key,box) in sources){
            bool present=installed.TryGetValue(key,out var release);var latest=Current(key);bool newer=latest?.State=="Update available";
            box.IsEnabled=sourceStatusKnown&&CatalogUpdater.CanSelectSource(present,allow||newer,running);
            if(present&&!allow&&!newer)box.IsChecked=false;
            string status=key switch
            {
                "Open Food Facts" => present ? "Installed — manual refresh only" : "Not installed — deferred",
                "UK CoFID" or Food.AfcdSource => present ? "Installed — manual refresh" : "Not installed",
                _ => latest?.State ?? (present ? "Installed — not checked" : "Not installed")
            };
            if(latest?.State=="Check failed"&&present)status="Installed — release check unavailable";
            string info=$"{status}   |   Installed: {CatalogReleaseManager.DisplayRelease(key,release)}";
            if(counts.TryGetValue(key,out var count))info+=$"   |   {count:N0} catalog records";
            if(latest!=null){info+=$"\nPublished: {CatalogReleaseManager.DisplayRelease(key,latest.Available)}   |   Last checked: {latest.CheckedAt.ToLocalTime():g}";if(latest.State is "Check failed" or "Published edition verified")info+="\n"+latest.Detail;}
            details[key].Text=info;
            details[key].SetResourceReference(TextBlock.ForegroundProperty,newer?"PositiveText":(latest?.State is "Check failed" or "Published edition verified")?"WarningText":"MutedText");
            box.ToolTip=latest?.Detail??"Select to install; installed sources are protected unless a newer release is found or manual refresh is enabled.";
        }
        nutrientImport.IsEnabled = productImport.IsEnabled = sourceStatusKnown && !running && installed.ContainsKey("USDA");
        refresh.IsEnabled=sourceStatusKnown&&!running&&installed.Count>0;automatic.IsEnabled=!running;check.IsEnabled=sourceStatusKnown&&!running;start.IsEnabled=sourceStatusKnown&&!running;
        if(sourceStatusKnown)installedHint.Text="Up-to-date or unchecked installed releases stay locked. A detected newer release can be selected without the manual override. No downloads start automatically.";
    }
    void Append(string text){output.AppendText(text+Environment.NewLine);output.ScrollToEnd();}
    void RequestCancel(){if(!running)return;cancel.IsEnabled=false;phase.Text="Cancelling safely…";cancellation?.Cancel();}
    void Begin(){running=true;ApplySourceState();close.IsEnabled=choose.IsEnabled=false;cancel.IsEnabled=true;output.Clear();}
    void End(){running=false;cancellation=null;progressBar.IsIndeterminate=false;cancel.IsEnabled=false;close.IsEnabled=choose.IsEnabled=true;ReadSourceState();}
    async void Check_Click(object sender,RoutedEventArgs e)
    {
        if(running||!sourceStatusKnown)return;Begin();using var cts=new CancellationTokenSource();cancellation=cts;progressBar.IsIndeterminate=true;
        try{
            foreach(string source in new[]{"USDA","Health Canada"}){
                phase.Text=source=="Health Canada"?"Checking Health Canada release and dataset metadata…":"Checking "+source+" release information…";var result=await CatalogReleaseManager.Check(source,installed.GetValueOrDefault(source),cts.Token);settings.Results[source]=result;Append($"{source}: {result.State}. {result.Detail}");SaveSettings();
            }
            phase.Text=new[]{"USDA","Health Canada"}.Any(k=>Current(k)?.State is "Check failed" or "Published edition verified")?"Check finished; a release could not be verified. No food archives downloaded.":"Release check complete. No food archives downloaded.";progressBar.Value=100;
        }catch(OperationCanceledException){phase.Text="Release check cancelled.";progressBar.Value=0;}
        finally{End();}
    }
    async Task ImportUsdaSupplementAsync(bool nutrients)
    {
        if(running||!sourceStatusKnown||!installed.ContainsKey("USDA"))return;
        var d=new OpenFileDialog{Filter="USDA CSV archive (*.zip)|*.zip"};if(d.ShowDialog(this)!=true)return;
        Begin();using var cts=new CancellationTokenSource();cancellation=cts;progressBar.IsIndeterminate=true;
        var progress=new Progress<UpdateProgress>(p=>{if(running&&cancellation==cts){phase.Text=p.Message;if(p.Log)Append(p.Message);}});
        string subject = nutrients ? "Nutrient values" : "Product metadata";
        try
        {
            var count = await Task.Run(() => nutrients
                ? CatalogUpdater.BackfillUsdaNutrientValues(catalog, d.FileName, progress, cts.Token)
                : CatalogUpdater.BackfillUsdaMetadata(catalog, d.FileName, progress, cts.Token));
            Summary = $"Updated {(nutrients ? "nutrient values" : "product details")} for {count:N0} matching foods.";
            progressBar.Value = 100;
        }
        catch (OperationCanceledException) { Summary = $"{subject} import cancelled. Previous catalog retained."; progressBar.Value = 0; }
        catch (Exception ex) { Summary = $"{subject} import failed. {ex.Message}"; progressBar.Value = 0; }
        finally{Append(Summary);phase.Text=Summary;End();}
    }
    async void Start_Click(object sender,RoutedEventArgs e)
    {
        if(running||!sourceStatusKnown)return;
        var options=new UpdateOptions(usda.IsEnabled&&usda.IsChecked==true,cnf.IsEnabled&&cnf.IsChecked==true,off.IsEnabled&&off.IsChecked==true,restaurant)
        {
            Cofid = cofid.IsEnabled && cofid.IsChecked == true,
            Afcd = afcd.IsEnabled && afcd.IsChecked == true
        };
        if(!options.Usda&&!options.Cnf&&!options.Off&&!options.Cofid&&!options.Afcd&&options.Restaurant==null){Append("Select at least one source.");return;}
        string prompt = "Download and import the selected sources now?";
        if (options.Usda || options.Off) prompt += " Large archives can take considerable time and disk space.";
        if (options.Afcd) prompt += "\n\nChoose Yes to download AFCD under the FSANZ Data User Licence Agreement linked in the database manager.";
        if(MessageBox.Show(this,prompt,"Confirm database update",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        Begin();Summary="Update did not complete.";using var cts=new CancellationTokenSource();cancellation=cts;
        var progress=new Progress<UpdateProgress>(p=>{if(!running||cancellation!=cts)return;if(!cts.IsCancellationRequested)phase.Text=p.Message;progressBar.IsIndeterminate=p.Percent==null;if(p.Percent is double v)progressBar.Value=Math.Clamp(v,0,100);if(p.Log)Append(p.Message);});
        try{var result=await Task.Run(()=>CatalogUpdater.RunAsync(catalog,options,progress,cts.Token));Summary=result.Summary;Append(Summary);progressBar.Value=!result.Cancelled&&result.Failed==0?100:0;}
        catch(Exception ex){Summary="Update failed: "+ex.Message;Append(Summary);progressBar.Value=0;}
        finally{
            // Recheck installed versions on next scheduled check, even after a partial/cancelled update.
            if(options.Usda)settings.Results.Remove("USDA");if(options.Cnf)settings.Results.Remove("Health Canada");SaveSettings();
            foreach (var (_, box) in sources) box.IsChecked = false;
            restaurant=null;fileLabel.Text="No restaurant CSV selected";refresh.IsChecked=false;phase.Text=Summary;End();
        }
    }
}
