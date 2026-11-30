using CalorieSoft.Core;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
namespace NutritionDiary.Wpf;
public partial class MainWindow : Window
{
    FoodSearch? foodSearch;
    CancellationTokenSource? searchCancellation;
    readonly DispatcherTimer searchTimer=new(){Interval=TimeSpan.FromMilliseconds(350)};
    void SearchTextChanged(object sender,TextChangedEventArgs e){if(!ready||switchingLibrary)return;searchCancellation?.Cancel();searchTimer.Stop();searchTimer.Start();}
    void SearchTimerTick(object? sender,EventArgs e){searchTimer.Stop();if(ready)Run(Search);}
    void PriorityChanged(object sender,SelectionChangedEventArgs e){if(!ready)return;Run(()=>{S.SetGoals(new (string,double?)[]{("search_priority",SearchPriority.SelectedIndex+1)});Search();});}
    void GroupProductsChanged(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{S.SetGoals(new (string,double?)[]{("group_products",GroupProducts.IsChecked==true?1d:0d)});Search();});}
    HealthProfile healthProfile=new();
    Store? store; bool ready; List<DiaryEntry> entries=[];
    static readonly string[] Meals=["Breakfast","Morning snack","Lunch","Afternoon snack","Dinner","Evening snack"];
    const string FoodDragFormat="NutritionDiary.Wpf.FoodDrag";
    Point dragStart; object? dragCandidate; bool dragging;
    readonly DispatcherTimer dragScrollTimer = new(DispatcherPriority.Input) { Interval=TimeSpan.FromMilliseconds(40) };
    Border? highlightedDropTarget;
    bool draggingExercise;
    [StructLayout(LayoutKind.Sequential)]
    struct CursorPoint { public int X; public int Y; }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetCursorPos(out CursorPoint point);

    void HighlightDropTarget(Border? target)
    {
        if(highlightedDropTarget==target)return;
        if(highlightedDropTarget!=null)
        {
            highlightedDropTarget.SetResourceReference(Border.BackgroundProperty,"Surface");
            highlightedDropTarget.SetResourceReference(Border.BorderBrushProperty,"BorderLine");
        }
        highlightedDropTarget=target;
        if(target!=null)
        {
            target.SetResourceReference(Border.BackgroundProperty,"DropHighlight");
            target.SetResourceReference(Border.BorderBrushProperty,"FocusBorder");
        }
    }
    void StopDragScroll()
    {
        dragScrollTimer.Stop();
        HighlightDropTarget(null);
    }
    // Scroll continuously even if the pointer remains stationary in the OLE drag loop.
    void DragScrollTick(object? sender, EventArgs e)
    {
        if(!dragging || !DiaryScroll.IsVisible || !GetCursorPos(out var cursor))return;
        var position=DiaryScroll.PointFromScreen(new Point(cursor.X,cursor.Y));
        double height=DiaryScroll.ViewportHeight, width=DiaryScroll.ViewportWidth;
        if(height<=0 || width<=0 || position.X<0 || position.X>width || position.Y<0 || position.Y>height)
        { HighlightDropTarget(null); return; }
        double edge=Math.Min(44,height/3);
        double delta=position.Y<edge ? -18*(1-position.Y/edge) :
            position.Y>height-edge ? 18*(1-(height-position.Y)/edge) : 0;
        if(delta!=0 && DiaryScroll.ScrollableHeight>0)
            DiaryScroll.ScrollToVerticalOffset(Math.Clamp(DiaryScroll.VerticalOffset+delta,0,DiaryScroll.ScrollableHeight));
        // Re-evaluate the visible target as the content scrolls underneath the cursor.
        var node=DiaryScroll.InputHitTest(position) as DependencyObject;
        Border? target=null;
        while(node!=null && node!=DiaryScroll)
        {
            if(node is Border border && (draggingExercise ? border==ExerciseDropZone : border.Name=="MealDropTarget"))
            { target=border; break; }
            node=node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        HighlightDropTarget(target);
    }
    HashSet<(long,string)> favoriteKeys=new();
    HashSet<long> favoriteCatalogIds=new();
    void LoadFavorites(){favoriteKeys=S.FavoriteKeys();favoriteCatalogIds=favoriteKeys.Where(k=>k.Item2 is "Generic" or "Branded").Select(k=>k.Item1).ToHashSet();}
    bool IsMarked(TreeViewItem item)=>item.Tag switch{
        Food f=>favoriteKeys.Contains((f.Id,f.Kind)),
        Activity a=>favoriteKeys.Contains((a.Id,a.IsCustom?"CustomExercise":"Exercise")),
        CatalogNode {ItemId:long id}=>Library=="food"?favoriteCatalogIds.Contains(id):favoriteKeys.Contains((id,"Exercise")),_=>false};
    void MarkHeader(TreeViewItem item)
    {
        string label=item.Header is StackPanel panel&&panel.Tag is string original?original:item.Header?.ToString()??"";
        if(!IsMarked(item)){item.Header=label;return;}
        var header=new StackPanel{Orientation=Orientation.Horizontal,Tag=label};
        var star=new TextBlock{Text="★",Margin=new Thickness(0,0,5,0)};
        star.SetResourceReference(TextBlock.ForegroundProperty,"FavoriteText");
        header.Children.Add(star);
        header.Children.Add(new TextBlock{Text=label});item.Header=header;
    }
    void RefreshFavoriteHeaders(ItemsControl parent){foreach(var item in parent.Items.OfType<TreeViewItem>()){MarkHeader(item);RefreshFavoriteHeaders(item);}}
    void UpdateFavoriteButtons()
    {
        void Update(Button b,bool enabled,bool marked)
        {
            b.IsEnabled=enabled;
            b.Content=marked?"★ Remove from favorites":"☆ Add to favorites";
            if(marked)b.SetResourceReference(ForegroundProperty,"FavoriteText");
            else b.ClearValue(ForegroundProperty);
        }
        Update(FoodFavoriteButton,selectedFood!=null,selectedFood is Food f&&favoriteKeys.Contains((f.Id,f.Kind)));
        Update(ActivityFavoriteButton,selectedActivity!=null,selectedActivity is Activity a&&favoriteKeys.Contains((a.Id,a.IsCustom?"CustomExercise":"Exercise")));
    }
    void ChangeFavorite(long id,string kind,string name,bool add)
    {
        S.SetFavorite(id,kind,add);LoadFavorites();UpdateFavoriteButtons();RefreshFavoriteHeaders(LibraryTree);
        Status.Text=add?$"Added {name} to favorites.":$"Removed {name} from favorites.";
        if(FavoritesOnly.IsChecked==true)Search();
    }
    void FavoritesRibbon_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{DiaryTabs.SelectedIndex=0;SetLibrary(0);switchingLibrary=true;try{SearchBox.Clear();FilterBox.SelectedIndex=0;FavoritesOnly.IsChecked=true;}finally{switchingLibrary=false;}Search();});}
    MenuItem FavoriteMenu(long id,string kind,string name,Action? before=null)
    {
        bool add=!favoriteKeys.Contains((id,kind));var item=new MenuItem{Header=add?"☆ Add to favorites":"★ Remove from favorites"};
        item.Click+=(_,_)=>Run(()=>{before?.Invoke();ChangeFavorite(id,kind,name,add);});return item;
    }
    void DiaryRightClick(object sender,MouseButtonEventArgs e)
    {
        if(!ready||sender is not ListBox list||FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not ListBoxItem rowItem||rowItem.DataContext is not DiaryEntry row)return;
        e.Handled=true;rowItem.IsSelected=true;rowItem.Focus();Run(()=>{
            var menu=new ContextMenu{PlacementTarget=rowItem,Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint};
            var food=S.ResolveDiaryFood(row);
            if(food!=null)menu.Items.Add(FavoriteMenu(food.Id,food.Kind,food.Name,()=>S.LinkEntry(row,food)));
            else {var unavailable=new MenuItem{Header="Favorite unavailable — food match not unique",IsEnabled=false};menu.Items.Add(unavailable);
                var find=new MenuItem{Header="Find food in library…"};find.Click+=(_,_)=>Run(()=>{SetLibrary(0);switchingLibrary=true;try{FilterBox.SelectedIndex=0;FavoritesOnly.IsChecked=false;SearchBox.Text=row.Name;}finally{switchingLibrary=false;}Search();});menu.Items.Add(find);}
            menu.Items.Add(new Separator());var edit=new MenuItem{Header="Edit diary entry"};edit.Click+=(_,_)=>EditEntry_Click(this,new RoutedEventArgs());menu.Items.Add(edit);
            var remove=new MenuItem{Header="Remove from diary"};remove.Click+=(_,_)=>RemoveEntry_Click(this,new RoutedEventArgs());menu.Items.Add(remove);menu.IsOpen=true;
        });
    }
    void LibraryRightClick(object sender,MouseButtonEventArgs e)
    {
        if(!ready||FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) is not TreeViewItem item)return;
        Run(() => e.Handled = OpenLibraryMenu(item, Resolve(item), PlacementMode.MousePoint));
    }
    void LibraryKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!ready || (key != Key.Apps && (key != Key.F10 || Keyboard.Modifiers != ModifierKeys.Shift))
            || LibraryTree.SelectedItem is not TreeViewItem item)
            return;

        Run(() => e.Handled = OpenLibraryMenu(item, Resolve(item), PlacementMode.Bottom));
    }
    bool OpenLibraryMenu(TreeViewItem item, object? value, PlacementMode placement)
    {
        if (value is not (Food or Activity)) return false;

        item.IsSelected = true;
        item.Focus();
        var menu = new ContextMenu { PlacementTarget = item, Placement = placement };
        if (value is Food food)
        {
            menu.SetResourceReference(StyleProperty, "FoodActionMenu");
            var serving = ServingBox.SelectedItem as Serving;
            var quantity = QuantityBox.Text;
            foreach (var meal in Meals)
            {
                AddAction($"Add to {meal.ToLowerInvariant()}",
                    () => AddFoodToMeal(food, meal, serving, quantity), serving is not null);
            }

            menu.Items.Add(new Separator());
            AddAction("Copy to My Foods…",
                () => EditCustomFood("Copy to My Foods", food.Name, serving?.Label ?? food.Basis, NutritionPerServing(food, serving)));
            if (food.Kind == "Custom")
                AddAction("Edit custom food…", () => EditCustomFood("Edit custom food", food.Name, food.Unit, food.Nutrition, food.Id));
            menu.Items.Add(FavoriteMenu(food.Id, food.Kind, food.Name));
            AddAction("View food details…", () => ShowFoodDetails(food, serving));
        }
        else if (value is Activity activity)
        {
            menu.Items.Add(FavoriteMenu(activity.Id, activity.IsCustom ? "CustomExercise" : "Exercise", activity.Name));
        }

        menu.IsOpen = true;
        return true;

        void AddAction(string header, Action action, bool enabled = true)
        {
            var actionItem = new MenuItem { Header = header, IsEnabled = enabled };
            actionItem.Click += (_, _) => Run(action);
            menu.Items.Add(actionItem);
        }
    }
    Food? selectedFood; Activity? selectedActivity; Exercise? selectedExercise;
    const string ActivityDragFormat="NutritionDiary.Wpf.ActivityDrag";
    ListBox? selectedDiaryList; DiaryEntry? selectedEntry;
    public record MealSection(string Name,List<DiaryEntry> Entries)
    {
        public string Summary => Entries.Count == 0 ? "" : $"{Entries.Count} food(s)  •  {F(Nutrients.Sum(Entries.Select(x=>x.Nutrition)).Calories)} Calories";
    }
    void RefreshMeals()
    {
        selectedDiaryList=null; selectedEntry=null; selectedExercise=null;
        // Preserve v0.1 Snacks (and any other pre-existing meal labels) without guessing their time of day.
        var names=Meals.Concat(entries.Select(x=>x.Meal).Where(m=>!Meals.Contains(m)).Distinct());
        MealSections.ItemsSource=names.Select(m=>new MealSection(m,entries.Where(x=>x.Meal==m).ToList())).ToList();
    }
    void DiarySelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(sender is not ListBox list)return;
        if(list.SelectedItem is DiaryEntry row)
        {
            var previous=selectedDiaryList; selectedDiaryList=list; selectedEntry=row; selectedExercise=null; DiaryExercises.SelectedItem=null;
            if(previous!=null&&previous!=list)previous.SelectedItem=null;
        }
        else if(selectedDiaryList==list){selectedDiaryList=null;selectedEntry=null;}
    }
    void DiaryDoubleClick(object sender,MouseButtonEventArgs e)
    {
        if(sender is ListBox list && list.SelectedItem is DiaryEntry && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)!=null)
            EditEntry_Click(sender,e);
    }

    static bool IsTypingControl(object? source)
    {
        var node=source as DependencyObject;
        while(node!=null)
        {
            if(node is TextBox or PasswordBox or RichTextBox)return true;
            if(node is ComboBox combo && combo.IsEditable)return true;
            node=node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }
    void Window_PreviewKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Delete || Keyboard.Modifiers!=ModifierKeys.None || !ready)return;
        if(IsTypingControl(e.OriginalSource))return;
        if(ActiveExercise() is not null || selectedEntry is not null)
        {
            RibbonDelete_Click(sender,new RoutedEventArgs());
            e.Handled=true;
        }
    }
    static T? FindAncestor<T>(DependencyObject? node) where T:DependencyObject
    {
        while(node!=null)
        {
            if(node is T match)return match;
            node=node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
    int libraryMode;
    bool switchingLibrary;
    string Library => libraryMode is 1 or 3 ? "exercise" : "food";
    bool CustomLibrary => libraryMode is 2 or 3;
    static readonly string[] LibraryNames=["Foods","Exercise","Custom Foods","Custom Exercises"];
    void LibraryRibbon_Click(object sender,RoutedEventArgs e)
    {
        if(!ready || sender is not RadioButton button || !int.TryParse(button.Tag?.ToString(),out int mode))return;
        Run(()=>{DiaryTabs.SelectedIndex=0;SetLibrary(mode);});
    }
    void LibraryRibbon_Checked(object sender,RoutedEventArgs e)
    {
        // Also handle keyboard-driven radio selection; programmatic changes already set libraryMode.
        if(!ready || sender is not RadioButton button || !int.TryParse(button.Tag?.ToString(),out int mode) || mode==libraryMode)return;
        Run(()=>{DiaryTabs.SelectedIndex=0;SetLibrary(mode);});
    }
    void SetLibrary(int mode)
    {
        if(mode<0 || mode>=LibraryNames.Length)throw new ArgumentOutOfRangeException(nameof(mode));
        bool changed=libraryMode!=mode;
        libraryMode=mode;
        RadioButton[] buttons=[RibbonFoods,RibbonExercise,RibbonCustomFoods,RibbonCustomExercises];
        buttons[mode].IsChecked=true;
        LibraryHeading.Text=LibraryNames[mode];
        if(!changed)return; // Clicking the active library retains the current search/tree.
        switchingLibrary=true;
        try{SearchBox.Clear();FilterBox.SelectedIndex=0;FavoritesOnly.IsChecked=false;}
        finally{switchingLibrary=false;}
        Search();
    }
    void ClearSearch_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{SearchBox.Clear();Search();});}
    TreeViewItem Branch(CatalogNode node,string library)
    {
        var item=new TreeViewItem{Header=node.Label,Tag=node,Padding=new Thickness(2)};
        if(node.ItemId is null){
            item.Items.Add(new TreeViewItem{Header="Expand to browse"});
            item.Expanded+=(sender,e)=>{if(e.Source!=item)return;Run(()=>{if(item.Items.Count==1&&item.Items[0] is TreeViewItem placeholder&&placeholder.Tag is null){item.Items.Clear();AppendPage(item,library,node.NodeId,long.MinValue);}});};
        }
        MarkHeader(item);return item;
    }
    void AppendPage(TreeViewItem parent,string library,long nodeId,long after)
    {
        var page=S.Children(library,nodeId,after);
        foreach(var child in page.Take(CatalogBrowser.PageSize))parent.Items.Add(Branch(child,library));
        if(page.Count>CatalogBrowser.PageSize){
            long cursor=page[CatalogBrowser.PageSize-1].NodeId;
            var more=new TreeViewItem{Header=$"Show next {CatalogBrowser.PageSize} items…",Tag="page"};
            more.SetResourceReference(ForegroundProperty,"Accent");
            more.Items.Add(new TreeViewItem{Header="Expand to load"});
            more.Expanded+=(sender,e)=>{if(e.Source!=more||!ready)return;e.Handled=true;Run(()=>{parent.Items.Remove(more);AppendPage(parent,library,nodeId,cursor);});};
            parent.Items.Add(more);
        }
    }
    object? Resolve(TreeViewItem? item)
    {
        if(item?.Tag is CatalogNode {ItemId:long id})return Library=="food"?(object?)S.CatalogFood(id):S.CatalogActivity(id);
        return item?.Tag is Food or Activity?item.Tag:null;
    }
    void TreeSelected(object sender,RoutedPropertyChangedEventArgs<object> e){if(!ready)return;Run(()=>SelectLibraryItem(Resolve(e.NewValue as TreeViewItem)));}
    void SelectLibraryItem(object? value)
    {
        selectedFood=value as Food;selectedActivity=value as Activity;UpdateFavoriteButtons();
        FoodTitle.Text=selectedFood is Food selected?$"{selected.Name} — {selected.Source}":"Select a food";
        ProductInfo.Text=selectedFood is Food {Kind:"Branded"} product?$"GTIN: {product.Barcode??"not available"}  •  Published: {product.Published??"unknown"}":"";
        ServingBox.ItemsSource=selectedFood is Food f?S.Servings(f):new List<Serving>();ServingBox.SelectedIndex=0;Preview();
        ActivityTitle.Text=selectedActivity?.Name??"Select an exercise";
        ActivityInfo.Text=selectedActivity is Activity a ? (a.IsCustom?(a.Rate is double r?$"Custom rate: {F(r)} Calories/min; editable at logging.":"Custom exercise • enter calories when logging."):(ExerciseMetCatalog.Find(a.Name) is ActivityMet met?$"Optional adult MET estimate ({F(met.Value)} MET); confirm weight and activity conditions when logging.":"Enter Calories manually; legacy rate units are not verified.")) : "Expand a category or search for an activity.";
    }
    void TreeDragStart(object sender,MouseButtonEventArgs e)
    {
        dragCandidate = null;
        if (!ready || FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) is not TreeViewItem item)
            return;

        dragStart = e.GetPosition(LibraryTree);
        Run(() =>
        {
            var value = Resolve(item);
            if (e.ClickCount == 2 && value is Food)
                e.Handled = OpenLibraryMenu(item, value, PlacementMode.Bottom);
            else
                dragCandidate = value;
        });
    }
    void TreeDragMove(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed){dragCandidate=null;return;}
        if(!ready||dragging||dragCandidate is null)return;
        var point=e.GetPosition(LibraryTree);
        if(Math.Abs(point.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        var value=dragCandidate;dragCandidate=null;dragging=true;
        try{Run(()=>{if(!Equals(value,selectedFood)&&!Equals(value,selectedActivity))SelectLibraryItem(value);draggingExercise=value is Activity;dragScrollTimer.Start();DragDrop.DoDragDrop(LibraryTree,new DataObject(value is Food?FoodDragFormat:ActivityDragFormat,value),DragDropEffects.Copy);});}finally{StopDragScroll();dragging=false;}
    }
    void Meal_DragOver(object sender,DragEventArgs e)
    {
        bool valid=ready&&e.Data.GetDataPresent(FoodDragFormat)&&e.AllowedEffects.HasFlag(DragDropEffects.Copy);
        e.Effects=valid?DragDropEffects.Copy:DragDropEffects.None;
        if(sender is Border border)HighlightDropTarget(valid?border:null);
        e.Handled=true;
    }
    void Meal_DragLeave(object sender,DragEventArgs e)
    {
        if(sender is Border border && highlightedDropTarget==border)HighlightDropTarget(null);
        e.Handled=true;
    }
    void Meal_Drop(object sender,DragEventArgs e)
    {
        StopDragScroll();
        e.Handled=true;e.Effects=DragDropEffects.None;
        if(sender is not Border border)return;
        if(!ready||border.DataContext is not MealSection meal||!e.Data.GetDataPresent(FoodDragFormat)||e.Data.GetData(FoodDragFormat) is not Food food)return;
        Run(()=>{
            var servings=S.Servings(food);
            if(servings.Count==0)throw new ArgumentException("No serving options for this food.");
            var current=selectedFood is Food selected&&selected==food?ServingBox.SelectedItem as Serving:null;
            var initial=double.TryParse(QuantityBox.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var q)&&double.IsFinite(q)&&q>0?q:1;
            var date=DateKey;
            var dialog=new FoodDropDialog(this,food,meal.Name,servings,current,initial,healthProfile);
            if(dialog.ShowDialog()!=true)return;
            SaveFoodEntry(date, meal.Name, food, dialog.SelectedServing, dialog.Quantity);
            e.Effects=DragDropEffects.Copy;
        });
    }
    void SaveFoodEntry(string date, string meal, Food food, Serving serving, double quantity)
    {
        S.AddEntry(date, meal, food, serving, quantity);
        foreach (ComboBoxItem item in MealBox.Items)
        {
            if ((string)item.Content != meal) continue;
            MealBox.SelectedItem = item;
            break;
        }
        RefreshDay();
        Status.Text = $"Added {quantity:G} × {serving.Label} to {meal}.";
    }
    static readonly string[] NutrientNames=["Calories","Carbohydrate (g)","Fat (g)","Protein (g)","Fiber (g)","Saturated fat (g)","Cholesterol (mg)","Sodium (mg)","Sugar (g)","Calcium (mg)"];
    public MainWindow(){InitializeComponent();dragScrollTimer.Tick+=DragScrollTick;releaseTimer.Tick+=ReleaseTimer_Tick;searchTimer.Tick+=SearchTimerTick;}
    string DateKey=>(Day.SelectedDate??DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    Store S=>store??throw new InvalidOperationException("Database unavailable");
    void Run(Action a){try{a();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Nutrition Diary",MessageBoxButton.OK,MessageBoxImage.Warning);}}
    static string F(double? v)=>v?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
    static double Number(string text,string name,bool positive=false){if(!double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out double v)||!double.IsFinite(v)||v<0||(positive&&v==0))throw new ArgumentException($"Enter a valid {(positive?"positive":"nonnegative")} number for {name}.");return v;}
    static double? Optional(string text,string name,bool positive=false)=>string.IsNullOrWhiteSpace(text)?null:Number(text,name,positive);
    static string Combo(ComboBox c)=>(c.SelectedItem as ComboBoxItem)?.Content?.ToString()??"All";
    static string Required(string v,string label)=>string.IsNullOrWhiteSpace(v)?throw new ArgumentException($"Enter {label}."):v.Trim();
    void Window_Loaded(object sender,RoutedEventArgs e){Run(()=>{store=new Store();LoadFavorites();foodSearch=new FoodSearch(S.CatalogPath,S.LocalPath);try{healthProfile=HealthIntegration.Load(S.LocalPath);}catch(Exception ex){MessageBox.Show(this,"Health profile could not be loaded. Guidance is disabled until you save a new profile. "+ex.Message,"CalorieSoft",MessageBoxButton.OK,MessageBoxImage.Warning);}ExerciseName.ItemsSource=S.ExerciseNames();Day.SelectedDate=DateTime.Today;FilterBox.SelectedIndex=0;MealBox.SelectedIndex=0;SearchPriority.SelectedIndex=Math.Clamp((int)(S.Goal("search_priority")??1)-1,0,3);GroupProducts.IsChecked=(S.Goal("group_products")??1)>0;ready=true;RefreshDay();Search();releaseTimer.Start();_ = CheckCatalogReleases();});}
    void Window_Closed(object? sender,EventArgs e){ready=false;searchTimer.Stop();searchCancellation?.Cancel();foodSearch?.Cancel();releaseTimer.Stop();releaseTimer.Tick-=ReleaseTimer_Tick;releaseCancellation?.Cancel();StopDragScroll();dragScrollTimer.Tick-=DragScrollTick;store?.Dispose();}
    void DayChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready)return;
        DiaryCalendarPopup.IsOpen=false;
        Run(()=>{RefreshDay();DiaryScroll.ScrollToTop();});
    }
    void Calendar_Click(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        if(DiaryCalendarPopup.IsOpen){DiaryCalendarPopup.IsOpen=false;return;}
        Day.DisplayDate=Day.SelectedDate??DateTime.Today;
        DiaryCalendarPopup.IsOpen=true;
        Day.Focus();
    }
    void Calendar_KeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){DiaryCalendarPopup.IsOpen=false;CalendarButton.Focus();e.Handled=true;}
    }
    void PreviousDay(object sender,RoutedEventArgs e)=>Day.SelectedDate=(Day.SelectedDate??DateTime.Today).AddDays(-1);
    void NextDay(object sender,RoutedEventArgs e)=>Day.SelectedDate=(Day.SelectedDate??DateTime.Today).AddDays(1);
    void Today_Click(object sender,RoutedEventArgs e)=>Day.SelectedDate=DateTime.Today;
    void RefreshDay()
    {
        DiaryDateLabel.Text=(Day.SelectedDate??DateTime.Today).ToString("dddd, dd MMM yyyy",CultureInfo.GetCultureInfo("en-CA"));
        entries=S.Entries(DateKey);RefreshMeals();var ex=S.Exercises(DateKey);ExerciseGrid.ItemsSource=ex;DiaryExercises.ItemsSource=ex;
        ExerciseSummary.Text=ex.Count==0?"":$"{F(ex.Sum(x=>x.Minutes))} min • {F(ex.Sum(x=>x.Calories))} Calories logged";
        RefreshTargets();var ck=S.CheckInFor(DateKey);WeightBox.Text=ck.Weight?.ToString(CultureInfo.CurrentCulture)??"";StepsBox.Text=ck.Steps?.ToString(CultureInfo.CurrentCulture)??"";NoteBox.Text=ck.Note;CheckInGrid.ItemsSource=S.CheckIns();
    }
    void Search()
    {
        searchTimer.Stop();searchCancellation?.Cancel();searchCancellation=null;
        LibraryTree.Items.Clear();SelectLibraryItem(null);bool food=Library=="food",custom=CustomLibrary;bool fav=FavoritesOnly.IsChecked==true;string query=SearchBox.Text.Trim();
        FoodDetails.Visibility=food?Visibility.Visible:Visibility.Collapsed;ActivityDetails.Visibility=food?Visibility.Collapsed:Visibility.Visible;
        GroupProducts.Visibility=food&&!custom?Visibility.Visible:Visibility.Collapsed;FilterBox.Visibility=food&&!custom?Visibility.Visible:Visibility.Collapsed;SearchPriority.Visibility=food&&!custom?Visibility.Visible:Visibility.Collapsed;ActivityTools.Visibility=!food&&custom?Visibility.Visible:Visibility.Collapsed;NewCustomFoodButton.Visibility=food&&custom?Visibility.Visible:Visibility.Collapsed;
        var filter=Combo(FilterBox);if(!custom&&!fav&&query.Length==0&&(!food||filter=="All")){
            IEnumerable<CatalogNode> roots = S.Children(Library, null);
            if (food)
                roots = roots.OrderBy(node => node.NodeId == CatalogBrowser.OtherRoot)
                    .ThenBy(node => node.Label, StringComparer.CurrentCultureIgnoreCase);
            foreach (var node in roots) LibraryTree.Items.Add(Branch(node, Library));
            ResultCount.Text = food ? "Browse food categories" : "Browse original activities";
            return;
        }
        if(food){_ = SearchFoods(query,custom?"Custom":filter,fav,Combo(SearchPriority));}
        else{var results=S.Activities(custom,query,fav);foreach(var a in results){var item=new TreeViewItem{Header=a.Name,Tag=a};MarkHeader(item);LibraryTree.Items.Add(item);}ResultCount.Text=$"{results.Count:N0} results";}
    }
    async Task SearchFoods(string query,string filter,bool fav,string priority)
    {
        if(foodSearch is null)return;
        using var cts=new CancellationTokenSource();searchCancellation=cts;
        ResultCount.Text="Searching…";
        try{
            string? fallback=null;
            var results=await foodSearch.SearchAsync(query,filter,fav,priority,message=>{
                if(message.StartsWith("Basic search:"))fallback=message;
                Dispatcher.BeginInvoke(new Action(()=>{
                    if(ready&&searchCancellation!=null&&!searchCancellation.IsCancellationRequested&&(ReferenceEquals(searchCancellation,cts)||message.StartsWith("Indexing")||message.StartsWith("Building")))
                        ResultCount.Text=message.StartsWith("Basic search:")?"Index unavailable — searching normally…":message;
                }));
            },cts.Token);
            if(!ready||cts.IsCancellationRequested||!ReferenceEquals(searchCancellation,cts))return;
            TreeViewItem FoodItem(Food f){var item=new TreeViewItem{Header=$"{f.Name}  •  {F(f.Calories)} Calories / {f.Basis}  •  {f.Source}"+(f.Published!=null?$"  •  {f.Published}":""),Tag=f};MarkHeader(item);return item;}
            var groups=GroupProducts.IsChecked==true&&filter is not ("Recently used" or "Custom")?ProductIdentity.Groups(results):results.Select(f=>new List<Food>{f}).ToList();
            foreach(var group in groups){if(group.Count==1){LibraryTree.Items.Add(FoodItem(group[0]));continue;}
                var first=group[0];var sameCode=ProductIdentity.Gtin(first.Barcode)!=null;var parent=new TreeViewItem{Header=$"{first.Name}  •  {group.Count} {(sameCode?"barcode matches":"possible duplicates")} — expand to compare",ToolTip="All returned records are preserved. Expand and select the exact food/label you want."};
                foreach(var f in group)parent.Items.Add(FoodItem(f));LibraryTree.Items.Add(parent);
            }
            ResultCount.Text=$"{results.Count:N0} records / {groups.Count:N0} results (max {(filter=="Recently used"?100:500)})"+(fallback!=null?" • Basic search":"");
            if(results.Count==0&&ProductIdentity.Gtin(query)!=null)ResultCount.Text="No matching barcode. Import USDA product metadata or check the selected source.";
            if(fallback!=null)Status.Text=fallback;
            else if(Status.Text.StartsWith("SQLite Error")||Status.Text.StartsWith("Basic search:"))Status.Text="Food search ready.";
        }catch(OperationCanceledException){}catch(Exception ex){if(ready&&ReferenceEquals(searchCancellation,cts)&&!cts.IsCancellationRequested){ResultCount.Text="Search unavailable — try again";Status.Text=ex.Message;}}
        finally{if(ReferenceEquals(searchCancellation,cts))searchCancellation=null;}
    }
    void Search_Click(object sender,RoutedEventArgs e){if(ready)Run(Search);}
    void Search_KeyDown(object sender,KeyEventArgs e){if(e.Key==Key.Enter&&ready){Run(Search);e.Handled=true;}}
    void FilterChanged(object sender,RoutedEventArgs e){if(ready&&!switchingLibrary)Run(Search);}
    void PreviewChanged(object sender,RoutedEventArgs e){if(ready)Preview();}
    void HealthAdvisor_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{Nutrients? selected=null;if(selectedFood is Food f&&ServingBox.SelectedItem is Serving sv&&double.TryParse(QuantityBox.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var q)&&double.IsFinite(q)&&q>0&&f.Reference>0&&double.IsFinite(q*sv.Amount/f.Reference))selected=f.Nutrition.Scale(q*sv.Amount/f.Reference);var d=new HealthAdvisorWindow(this,healthProfile,Nutrients.Sum(entries.Select(x=>x.Nutrition)),S.Water(DateKey),DateKey,selected,selectedFood?.Name);if(d.ShowDialog()==true){HealthIntegration.Save(S.LocalPath,d.Profile);healthProfile=d.Profile;Preview();Status.Text="Health profile saved locally.";}});}
    void Preview(){if(FoodHealthButton!=null)FoodHealthButton.Visibility=healthProfile.Enabled&&selectedFood!=null?Visibility.Visible:Visibility.Collapsed;if(selectedFood is not Food f||ServingBox.SelectedItem is not Serving s){FoodPreview.Text="";return;}try{var n=f.Nutrition.Scale(Number(QuantityBox.Text,"quantity",true)*s.Amount/f.Reference);FoodPreview.Text=$"{F(n.Calories)} Calories  •  Carbs {F(n.Carbs)} g  •  Fat {F(n.Fat)} g  •  Protein {F(n.Protein)} g\nFiber {F(n.Fiber)} g  •  Sodium {F(n.Sodium)} mg  •  Sugar {F(n.Sugar)} g  •  Saturated fat {F(n.SatFat)} g";}catch(ArgumentException){FoodPreview.Text="Enter a positive quantity.";}}
    void AddFood_Click(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        Run(() =>
        {
            if (selectedFood is not Food food) throw new ArgumentException("Select a food and serving first.");
            AddFoodToMeal(food, Combo(MealBox), ServingBox.SelectedItem as Serving, QuantityBox.Text);
        });
    }
    void AddFoodToMeal(Food food, string meal, Serving? serving, string quantityText)
    {
        if (serving is null) throw new ArgumentException("Select a food and serving first.");
        var quantity = Number(quantityText, "quantity", true);
        var date = DateKey;
        if (healthProfile.Enabled)
        {
            var dialog = new FoodDropDialog(this, food, meal, S.Servings(food), serving, quantity, healthProfile);
            if (dialog.ShowDialog() != true) return;
            serving = dialog.SelectedServing;
            quantity = dialog.Quantity;
        }
        SaveFoodEntry(date, meal, food, serving, quantity);
    }
    void Favorite_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{if(selectedFood is not Food f)throw new ArgumentException("Select a food first.");ChangeFavorite(f.Id,f.Kind,f.Name,!favoriteKeys.Contains((f.Id,f.Kind)));});}
    void Custom_Click(object sender, RoutedEventArgs e)
    {
        if (ready) Run(() => EditCustomFood("New custom food", "", "serving"));
    }
    void EditCustomFood(string title, string name, string serving, Nutrients? nutrients = null, long? id = null)
    {
        var inputs = new List<(string, string, string)>
        {
            ("name", "Food name", name),
            ("serving", "Serving description (nutrients are for one serving)", serving)
        };
        var values = nutrients?.Values();
        inputs.AddRange(NutrientNames.Select((label, index) =>
            ($"n{index}", $"{label} (blank = unknown)", values?[index]?.ToString("R", CultureInfo.CurrentCulture) ?? "")));
        var dialog = new InputDialog(this, title, inputs);
        if (dialog.ShowDialog() != true) return;

        name = Required(dialog.Get("name"), "food name");
        serving = Required(dialog.Get("serving"), "serving description");
        nutrients = Nutrients.From(NutrientNames.Select((label, index) => Optional(dialog.Get($"n{index}"), label)).ToArray());
        if (id is long customId)
            S.UpdateCustom(customId, name, serving, nutrients);
        else
            S.AddCustom(name, serving, nutrients);

        SetLibrary(2);
        switchingLibrary = true;
        try
        {
            SearchBox.Text = name;
            FavoritesOnly.IsChecked = false;
        }
        finally { switchingLibrary = false; }
        Search();
        Status.Text = "Custom food saved.";
    }
    void ShowFoodDetails(Food food, Serving? serving)
    {
        var values = NutrientNames.Zip(NutritionPerServing(food, serving).Values(), (label, value) => (label, F(value)));
        new FoodDetailsDialog(this, food, serving?.Label ?? food.Basis, values).ShowDialog();
    }
    static Nutrients NutritionPerServing(Food food, Serving? serving) =>
        serving is null ? food.Nutrition : food.Nutrition.Scale(serving.Amount / food.Reference);
    void EditEntry_Click(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        Run(()=>{
            if(selectedEntry is not DiaryEntry row)throw new ArgumentException("Select a diary entry first.");
            var food=S.ResolveDiaryFood(row);
            var plan=DiaryServingEdit.Create(row,food,food is null?new List<Serving>():S.Servings(food));
            var dialog=new DiaryFoodEditDialog(this,plan,Meals,healthProfile);
            if(dialog.ShowDialog()!=true)return;
            S.ChangeEntry(plan,dialog.Meal,dialog.SelectedServing,dialog.Quantity);
            RefreshDay();Status.Text=$"Updated {row.Name}: {dialog.Quantity:0.####} × {dialog.SelectedServing.Label}.";
        });
    }
    void RemoveEntry_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{if(selectedEntry is DiaryEntry row&&MessageBox.Show(this,"Remove selected food?","Confirm",MessageBoxButton.YesNo)==MessageBoxResult.Yes){S.RemoveEntry(row.Id);RefreshDay();}});}
    void CopyDay_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{var d=new CopyDateDialog(this,Day.SelectedDate??DateTime.Today);if(d.ShowDialog()!=true)return;var from=d.SourceDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);if(from==DateKey)throw new ArgumentException("Choose a different date.");S.CopyDay(from,DateKey);RefreshDay();Status.Text=$"Copied food entries from {d.SourceDate:dd MMM yyyy}.";});}
    void WaterMinus_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{S.SetWater(DateKey,Math.Max(0,S.Water(DateKey)-1));RefreshTargets();});}
    void WaterPlus_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{S.SetWater(DateKey,S.Water(DateKey)+1);RefreshTargets();});}
    void AddExercise_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{var name=Required(ExerciseName.Text,"exercise name");var activity=S.Activities(false).FirstOrDefault(a=>a.Name==name)??new Activity(0,name,true,null);var mins=Optional(ExerciseMinutes.Text,"minutes",true);var cal=Optional(ExerciseCalories.Text,"calories");if(!LogActivity(activity,mins,cal))return;ExerciseName.SelectedIndex=-1;ExerciseName.Text="";ExerciseMinutes.Clear();ExerciseCalories.Clear();});}
    void RemoveExercise_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{if(ExerciseGrid.SelectedItem is Exercise x){S.RemoveExercise(x.Id);RefreshDay();}});}
    void SaveCheckIn_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{int? steps=null;if(!string.IsNullOrWhiteSpace(StepsBox.Text)){if(!int.TryParse(StepsBox.Text,out int i)||i<0)throw new ArgumentException("Enter nonnegative whole steps.");steps=i;}S.SaveCheckIn(new(DateKey,Optional(WeightBox.Text,"weight",true),steps,NoteBox.Text));RefreshDay();Status.Text="Check-in saved.";});}
    static readonly (string Key,string Label,string Unit,bool Minimum)[] Goals=[("calorie_target","Calories","Calories",false),("carb_target","Carbs","g",false),("fat_target","Fat","g",false),("protein_target","Protein","g",false),("fiber_target","Fiber","g",true),("exercise_target","Exercise","min",true),("water_target","Fluid","cups",true)];
    void Target_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{var fields=Goals.Select(g=>(g.Key,$"{(g.Key=="calorie_target"?g.Label:$"{g.Label} ({g.Unit})")} — {(g.Minimum?"minimum":"budget")}; blank = unset",S.Goal(g.Key)?.ToString(CultureInfo.CurrentCulture)??"")).Append(("exercise_credit_percent","Exercise budget adjustment % (0 fixed, 50 partial, 100 full; active energy only)",EnergyBalance.Adjustment(S.Goal("exercise_credit_percent")).ToString(CultureInfo.CurrentCulture)));var d=new InputDialog(this,"Configure daily targets",fields);if(d.ShowDialog()!=true)return;var values=Goals.Select(g=>(g.Key,Optional(d.Get(g.Key),g.Label,true))).ToList();var pct=Optional(d.Get("exercise_credit_percent"),"exercise adjustment")??0;if(pct>100)throw new ArgumentException("Enter an adjustment from 0 to 100 percent.");values.Add(("exercise_credit_percent",pct));S.SetGoals(values);RefreshTargets();});}
    void RefreshCalorieBudget(double? value,double? baseGoal,List<Exercise> exercises)
    {
        double pct=EnergyBalance.Adjustment(S.Goal("exercise_credit_percent"));
        double logged=exercises.Sum(x=>x.Calories),active=exercises.Sum(x=>x.ActiveCredit);
        double? goal=EnergyBalance.Budget(baseGoal,active,pct);value=EnergyBalance.Known(value);
        bool hasGoal=goal.HasValue,known=value.HasValue,over=hasGoal&&known&&value!.Value>goal!.Value;
        CalorieBudgetAmount.Text=hasGoal?$"{F(value)} / {F(goal)}":$"{F(value)} Calories";
        CalorieBudgetBar.Value=hasGoal&&known?Math.Clamp(value!.Value/goal!.Value*100,0,100):0;
        CalorieBudgetBar.Opacity=hasGoal&&known?1:0.45;
        CalorieBudgetBar.SetResourceReference(ForegroundProperty,over?"DangerText":"Accent");
        CalorieBudgetStatus.SetResourceReference(TextBlock.ForegroundProperty,over?"DangerText":"MutedText");
        CalorieBudgetStatus.Text=!known?"Food Calories unknown: one or more entries lack calorie information.":!hasGoal?"Set a daily calorie target to see your remaining budget.":$"{F(Math.Abs(goal!.Value-value!.Value))} Calories {(over?"over budget":"remaining")} • {(pct==0?"fixed budget":$"base {F(baseGoal)} + {F(active*pct/100)} exercise credit ({F(pct)}%)")}";
        EnergySummary.Text=$"Food: {F(value)}  •  Exercise logged: {F(logged)}  •  Net logged: {F(EnergyBalance.Net(value,logged))} Calories";
        EnergyBasis.Text=logged>active?$"Active exercise: {F(active)} Calories; {F(logged-active)} total/unknown-basis excluded from credit.":"Exercise values are estimates or reported amounts. Net logged is not total energy balance.";
        EnergyBasis.ToolTip="Net logged = food Calories minus all logged exercise Calories; not total energy balance. Only active Calories qualify for optional budget credit. Avoid double counting activity already in your target.";
    }
    void RefreshTargets()
    {
        var n=Nutrients.Sum(entries.Select(x=>x.Nutrition));var ex=S.Exercises(DateKey);var water=S.Water(DateKey);WaterCount.Text=water.ToString(CultureInfo.CurrentCulture);
        double?[] current=[n.Calories,n.Carbs,n.Fat,n.Protein,n.Fiber,ex.Sum(x=>x.Minutes),water];TargetBars.Children.Clear();
        RefreshCalorieBudget(n.Calories,S.Goal("calorie_target"),ex);
        for(int i=1;i<Goals.Length;i++){
            var g=Goals[i];var goal=S.Goal(g.Key);var value=current[i];if(i==6){FluidStatus.Text=$"Fluid: {water} cups"+(goal is double wt?$" / {F(wt)} cups minimum ({F(Math.Max(0,wt-water))} remaining)":" • no target set");continue;}
            var grid=new Grid{Margin=new Thickness(0,1,0,1)};grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(66)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(172)});
            var label=new TextBlock{Text=g.Label,FontSize=12,VerticalAlignment=VerticalAlignment.Center};grid.Children.Add(label);
            var bar=new ProgressBar{Height=10,Minimum=0,Maximum=100,Value=goal is double t&&value is double v?Math.Clamp(v/t*100,0,100):0,Margin=new Thickness(4,0,7,0),Opacity=(goal is null||value is null)?0.45:1};
            bar.SetResourceReference(ForegroundProperty,goal is double budget&&value is double used&&!g.Minimum&&used>budget?"DangerText":"Accent");
            bar.SetResourceReference(BackgroundProperty,"ProgressTrack");
            Grid.SetColumn(bar,1);grid.Children.Add(bar);
            string status=$"{F(value)} {g.Unit}";if(goal is double target){status=$"{F(value)} / {F(target)} {g.Unit}";if(value is double actual)status+=actual>target&&!g.Minimum?$" • {F(actual-target)} over":actual>=target&&g.Minimum?" • met":$" • {F(Math.Max(0,target-actual))} left";else status+=" • unknown";}
            var txt=new TextBlock{Text=status,FontSize=11,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=status};Grid.SetColumn(txt,2);grid.Children.Add(txt);TargetBars.Children.Add(grid);
        }
        OtherTotals.Text=$"Sodium {F(n.Sodium)} mg • Sugar {F(n.Sugar)} g • Sat fat {F(n.SatFat)} g • Cholesterol {F(n.Cholesterol)} mg • Calcium {F(n.Calcium)} mg. — = unknown.";
    }
    void Exercise_DragOver(object sender,DragEventArgs e){bool valid=ready&&e.Data.GetDataPresent(ActivityDragFormat)&&e.AllowedEffects.HasFlag(DragDropEffects.Copy);e.Effects=valid?DragDropEffects.Copy:DragDropEffects.None;HighlightDropTarget(valid?ExerciseDropZone:null);e.Handled=true;}
    void Exercise_Drop(object sender,DragEventArgs e){StopDragScroll();e.Handled=true;e.Effects=DragDropEffects.None;if(ready&&e.Data.GetDataPresent(ActivityDragFormat)&&e.Data.GetData(ActivityDragFormat) is Activity a)Run(()=>{if(LogActivity(a))e.Effects=DragDropEffects.Copy;});}
    double? ExerciseWeight(){var current=S.CheckInFor(DateKey).Weight;if(current is >0)return current;return S.CheckIns().Where(x=>string.CompareOrdinal(x.Date,DateKey)<=0&&x.Weight is >0).Select(x=>x.Weight).FirstOrDefault();}
    bool LogActivity(Activity a,double? initialMinutes=null,double? initialCalories=null){var date=DateKey;var d=new ActivityDialog(this,a,ExerciseWeight(),initialMinutes:initialMinutes,initialCalories:initialCalories);if(d.ShowDialog()!=true)return false;S.AddExercise(date,a.Name,d.Minutes,d.Calories,d.EnergyMethod,d.EstimateWeight,d.EstimateRate,d.EstimateMet);RefreshDay();Status.Text=$"Logged {F(d.Minutes)} minutes of {a.Name}.";return true;}
    void AddActivity_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{if(selectedActivity is not Activity a)throw new ArgumentException("Select an exercise first.");LogActivity(a);});}
    void FavoriteActivity_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{if(selectedActivity is not Activity a)throw new ArgumentException("Select an exercise first.");var kind=a.IsCustom?"CustomExercise":"Exercise";ChangeFavorite(a.Id,kind,a.Name,!favoriteKeys.Contains((a.Id,kind)));});}
    void NewActivity_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>EditActivity(null));}
    void EditActivity_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{if(selectedActivity is not Activity {IsCustom:true} a)throw new ArgumentException("Select a custom exercise first.");EditActivity(a);});}
    void EditActivity(Activity? a){var d=new InputDialog(this,a is null?"New custom exercise":"Edit custom exercise",[("name","Exercise name",a?.Name??""),("rate","Calories per minute (optional; blank = manual entry)",a?.Rate?.ToString(CultureInfo.CurrentCulture)??"")]);if(d.ShowDialog()!=true)return;var name=Required(d.Get("name"),"exercise name");S.SaveActivity(a?.Id,name,Optional(d.Get("rate"),"calories per minute"));SetLibrary(3);FavoritesOnly.IsChecked=false;SearchBox.Text=name;Search();Status.Text="Custom exercise saved.";}
    void DeleteActivity_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{if(selectedActivity is not Activity {IsCustom:true} a)throw new ArgumentException("Select a custom exercise first.");if(MessageBox.Show(this,$"Delete {a.Name} from the custom library? Existing diary entries will stay.","Confirm",MessageBoxButton.YesNo)==MessageBoxResult.Yes){S.DeleteActivity(a.Id);LoadFavorites();Search();}});}
    void ExerciseDiarySelected(object sender,SelectionChangedEventArgs e){if(DiaryExercises.SelectedItem is Exercise x){selectedExercise=x;var prev=selectedDiaryList;selectedDiaryList=null;selectedEntry=null;if(prev!=null)prev.SelectedItem=null;}else selectedExercise=null;}
    void ExerciseDiaryDoubleClick(object sender,MouseButtonEventArgs e){if(FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)!=null)RibbonEdit_Click(sender,e);}
    void ExerciseGridDoubleClick(object sender,MouseButtonEventArgs e){if(FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject)!=null)RibbonEdit_Click(sender,e);}
    void ExerciseReport_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{var end=Day.SelectedDate??DateTime.Today;var rows=Enumerable.Range(0,7).Select(i=>{var date=end.AddDays(i-6);var ex=S.Exercises(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));return new ExerciseReportRow(date.ToString("ddd, dd MMM"),ex.Sum(x=>x.Minutes),ex.Sum(x=>x.Calories),ex.Sum(x=>x.ActiveCredit));}).ToList();new ExerciseReportWindow(this,rows).ShowDialog();});}
    void Charts_Click(object sender, RoutedEventArgs e) => ShowReports(ReportView.Overview);
    void ExerciseCharts_Click(object sender, RoutedEventArgs e) => ShowReports(ReportView.Exercise);

    void ShowReports(ReportView view)
    {
        if (!ready) return;
        Run(() => new ReportWindow(this, S, Day.SelectedDate ?? DateTime.Today, Meals, view).ShowDialog());
    }
    Exercise? ActiveExercise()=>DiaryTabs.SelectedIndex==1?ExerciseGrid.SelectedItem as Exercise:selectedExercise;
    void RibbonEdit_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{if(ActiveExercise() is Exercise x){var a=S.Activities(false).FirstOrDefault(activity=>activity.Name==x.Name)??new Activity(x.Id,x.Name,true,x.Rate);var d=new ActivityDialog(this,a,ExerciseWeight(),x);if(d.ShowDialog()==true){S.ChangeExercise(x.Id,d.Minutes,d.Calories,d.EnergyMethod,d.EstimateWeight,d.EstimateRate,d.EstimateMet);RefreshDay();}}else if(DiaryTabs.SelectedIndex==0)EditEntry_Click(sender,e);else throw new ArgumentException("Select an exercise or food diary entry first.");});}
    void RibbonDelete_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{if(ActiveExercise() is Exercise x){if(MessageBox.Show(this,"Remove selected exercise?","Confirm",MessageBoxButton.YesNo)==MessageBoxResult.Yes){S.RemoveExercise(x.Id);RefreshDay();}}else if(DiaryTabs.SelectedIndex==0)RemoveEntry_Click(sender,e);});}
    void ShowDiary_Click(object sender,RoutedEventArgs e)=>DiaryTabs.SelectedIndex=0;
    void ShowCheckIn_Click(object sender,RoutedEventArgs e)=>DiaryTabs.SelectedIndex=2;
    void ShowExerciseLog_Click(object sender,RoutedEventArgs e){if(ready)Run(()=>{DiaryTabs.SelectedIndex=1;SetLibrary(1);});}
    readonly DispatcherTimer releaseTimer=new(){Interval=TimeSpan.FromHours(1)};
    CancellationTokenSource? releaseCancellation;
    void ReleaseTimer_Tick(object? sender,EventArgs e)=>_ = CheckCatalogReleases();
    void ShowReleaseBadge(Dictionary<string,string> installed,ReleaseSettings settings)
    {
        int count=settings.Results.Values.Count(r=>r.State=="Update available"&&installed.TryGetValue(r.Source,out var v)&&v==r.Installed);
        DatabaseRibbonLabel.Text=count>0?$"{count} update{(count==1?"":"s")}\navailable":"Update\ndatabase";
        DatabaseRibbonLabel.SetResourceReference(TextBlock.ForegroundProperty,count>0?"PositiveText":"MutedText");
        DatabaseRibbonButton.ToolTip=count>0?$"{count} food database release(s) available. Click to review; nothing downloaded automatically.":"Check and manage food database releases";
    }
    async Task CheckCatalogReleases()
    {
        if(!ready||store==null||releaseCancellation!=null)return;
        var path=S.CatalogPath;using var cts=new CancellationTokenSource();releaseCancellation=cts;
        try{
            var settings=CatalogReleaseManager.Load(path);var installed=CatalogUpdater.InstalledSources(path);ShowReleaseBadge(installed,settings);
            var due=new[]{"USDA","Health Canada"}.Where(source=>installed.TryGetValue(source,out var version)&&CatalogReleaseManager.IsDue(source,version,settings,DateTimeOffset.UtcNow)).ToArray();
            if(due.Length==0)return;
            DatabaseRibbonButton.ToolTip="Checking published releases (no archive download)";
            foreach(var source in due){settings.Results[source]=await CatalogReleaseManager.Check(source,installed[source],cts.Token);cts.Token.ThrowIfCancellationRequested();CatalogReleaseManager.Save(path,settings);}
            if(!cts.IsCancellationRequested)ShowReleaseBadge(installed,settings);
        }catch(OperationCanceledException) when(cts.IsCancellationRequested){}catch(Exception ex){if(!cts.IsCancellationRequested)DatabaseRibbonButton.ToolTip="Release check could not complete: "+ex.Message;}
        finally{releaseCancellation=null;}
    }
    async void UpdateCatalog_Click(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        releaseCancellation?.Cancel();searchTimer.Stop();searchCancellation?.Cancel();ready=false;
        // Close background SQLite connections before replacing the catalog.
        try{
            IsEnabled=false;
            if(foodSearch!=null)await foodSearch.StopAsync();
            if(!IsLoaded)return;
            IsEnabled=true;
            var path=S.CatalogPath;var dialog=new CatalogUpdateDialog(this,path);
            store?.Dispose();store=null;
            try{dialog.ShowDialog();}
            finally{store=new Store();LoadFavorites();foodSearch=new FoodSearch(S.CatalogPath,S.LocalPath);ready=true;RefreshDay();Search();}
            Status.Text=$"Food catalog: {S.CountCatalog():N0} records. {dialog.Summary}";
            _ = CheckCatalogReleases();
        }catch(Exception ex){if(store!=null){foodSearch=new FoodSearch(S.CatalogPath,S.LocalPath);ready=true;}MessageBox.Show(this,ex.Message,"CalorieSoft",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{IsEnabled=true;}
    }
    void Appearance_Click(object sender,RoutedEventArgs e)
    {
        var appearance=((App)Application.Current).Appearance;
        new AppearanceDialog(this,appearance).ShowDialog();
    }

    void Help_Click(object sender,RoutedEventArgs e)=>MessageBox.Show(this,"Choose Foods, Exercise, Custom Foods or Custom Exercises on the ribbon. Browse categories or search the selected library. Double-click or right-click a food in the library for meal, favorite, and custom-food actions. You can also drag a food or exercise to its diary section. Use Targets to set your own budgets and minimums. Exercise logging distinguishes active and total/unknown Calories. Selected activities support adult MET estimates. Targets can optionally credit active Calories. Fixed budget is the default. Open Charts & reports on the ribbon to explore or export your diary history. Use Appearance to choose a mode and color theme. Check current product labels for legacy foods.","CalorieSoft v0.5.11");
    static string Csv(string v){if(v.Length>0&&"=+-@\t\r".Contains(v[0]))v="'"+v;return "\""+v.Replace("\"","\"\"")+"\"";}
    void Export_Click(object sender,RoutedEventArgs e){if(!ready)return;Run(()=>{var dialog=new SaveFileDialog{Filter="CSV file (*.csv)|*.csv",FileName=$"diary-{DateKey}.csv"};if(dialog.ShowDialog(this)!=true)return;using var w=new StreamWriter(dialog.FileName,false,new UTF8Encoding(true));w.WriteLine("Date,Meal,Food,Serving,Quantity,Calories,Carbs_g,Fat_g,Protein_g,Fiber_g,SaturatedFat_g,Cholesterol_mg,Sodium_mg,Sugar_g,Calcium_mg");foreach(var x in entries){w.WriteLine(string.Join(",",new[]{Csv(x.Date),Csv(x.Meal),Csv(x.Name),Csv(x.Serving),x.Quantity.ToString("R",CultureInfo.InvariantCulture)}.Concat(x.Nutrition.Values().Select(v=>v?.ToString("R",CultureInfo.InvariantCulture)??""))));}Status.Text="Food diary exported.";});}
}
