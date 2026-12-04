"""Run independent checks on the bundled SQLite catalog and WPF markup.
This is not a C# build or an application runtime test.
"""
import sqlite3, xml.etree.ElementTree as ET, re, math, pathlib
root=pathlib.Path(__file__).resolve().parents[1];p=root/'src/NutritionDiary.Wpf';db=sqlite3.connect(p/'Data/catalog.sqlite')
assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
assert not db.execute('PRAGMA foreign_key_check').fetchall()
assert db.execute('SELECT COUNT(*) FROM foods').fetchone()==(62263,)
assert db.execute('SELECT COUNT(*) FROM servings').fetchone()==(128303,)
assert db.execute('SELECT COUNT(*) FROM exercises').fetchone()==(116,)
assert db.execute('SELECT COUNT(*) FROM foods WHERE calories IS NULL OR reference<=0').fetchone()==(0,)
assert db.execute('SELECT COUNT(*) FROM foods f WHERE NOT EXISTS(SELECT 1 FROM servings s WHERE s.food_id=f.id)').fetchone()==(0,)
for name,serving,expected in [('Fruits, Fresh: Banana, edible portion','medium, 7" to 7-7/8" long (4.2 oz)',105.02),('Fruits, Fresh: Apples, w. skin, raw, edible portion','g',.52),('Bagels: Plain (3 oz) w. Cream Cheese (2 tablespoons)','bagel',450.0)]:
    result=db.execute('SELECT f.calories*s.amount/f.reference FROM foods f JOIN servings s ON f.id=s.food_id WHERE f.name=? AND s.label=?',(name,serving)).fetchone()
    assert result and math.isclose(result[0],expected,abs_tol=.01),(name,result)
for f in [p/'MainWindow.xaml',p/'App.xaml',p/'CalorieContext.Wpf.csproj',*(p/'Diary').glob('*.xaml'),*(p/'Ribbon').glob('*.xaml')]: ET.parse(f)
code='\n'.join(f.read_text(encoding='utf-8-sig') for f in sorted(p.rglob('MainWindow*.cs'))
               if not {'bin','obj'}.intersection(f.relative_to(p).parts))
markup=(p/'MainWindow.xaml').read_text()
events=r'\b(?:Click|Loaded|Closed|SelectedDateChanged|SelectionChanged|KeyDown|Checked|Unchecked|TextChanged|PreviewMouseLeftButtonDown|PreviewMouseRightButtonUp|PreviewMouseMove|PreviewDragOver|DragLeave|PreviewDrop|MouseDoubleClick|SelectedDatesChanged|PreviewKeyDown|ColumnReordered|DateValidationError)="([A-Za-z_][A-Za-z_0-9]*)"'
for method in re.findall(events,markup): assert re.search(r'\b'+method+r'\s*\(',code),method
for view in (p/'Diary').glob('*.xaml'):
    handlers='\n'.join(f.read_text(encoding='utf-8-sig') for f in sorted(view.parent.glob(view.stem+'.*.cs')))
    for method in re.findall(events,view.read_text()):
        assert re.search(r'\b'+method+r'\s*\(',handlers),method
# Exercise and food database source identity is recorded.
assert db.execute("SELECT value FROM metadata WHERE key='source_date'").fetchone()==('2007-01-06',)
# Run the actual SQLite schema statements extracted from Store.cs independently.
store=(p/'Store.cs').read_text();defs=re.search(r'const string Defs="([^"]+)"',store).group(1);schema=re.search(r'Execute\(local,\$"""(.*?)"""\);',store,re.S).group(1).replace('{Defs}',defs);local=sqlite3.connect(':memory:');local.executescript(schema)
local.execute("INSERT INTO entries(day,meal,name,serving,quantity,calories) VALUES('2026-11-28','Breakfast','Banana','medium',1,105.02)")
assert local.execute("SELECT calories FROM entries").fetchone()==(105.02,)
assert local.execute("SELECT sodium FROM entries").fetchone()==(None,)
# Verify v0.1 data remains readable and new meal ordering keeps legacy entries.
for meal in ['Snacks','Dinner','Morning snack','Evening snack','Afternoon snack','Lunch']:
    local.execute("INSERT INTO entries(day,meal,name,serving,quantity,calories) VALUES('2026-11-28',?,'Test','serving',1,10)",(meal,))
order=re.search(r"ORDER BY CASE meal (.*?) END,id",store).group(0)
assert [r[0] for r in local.execute('SELECT meal FROM entries '+order)]==['Breakfast','Morning snack','Lunch','Afternoon snack','Dinner','Evening snack','Snacks']
assert 'FoodDropDialog' in code and 'AllowDrop="True"' in markup
print('PASS: v0.2 meal ordering and legacy Snacks retention, drag/drop markup and handler names.')
print('PASS: database integrity, keys, catalog counts, sample serving scaling, XML, event names, local SQLite schema, NULL preservation.')
print('NOT RUN: C# compilation, NuGet restore, Windows/WPF runtime, original executable parity.')
# v0.3 original tree integrity, catalog coverage and additive migration.
assert db.execute('SELECT count(*) FROM catalog_tree').fetchone()==(72044,)
for library, table, roots in [('food','foods',18),('exercise','exercises',36)]:
    assert db.execute('SELECT count(*) FROM catalog_tree WHERE library=? AND parent_id IS NULL',(library,)).fetchone()==(roots,)
    assert not db.execute('SELECT a.node_id FROM catalog_tree a LEFT JOIN catalog_tree b ON a.library=b.library AND a.parent_id=b.node_id WHERE a.library=? AND a.parent_id IS NOT NULL AND (b.node_id IS NULL OR b.item_id IS NOT NULL OR b.node_id<=a.node_id)',(library,)).fetchall()
    assert not db.execute(f'SELECT id FROM {table} EXCEPT SELECT item_id FROM catalog_tree WHERE library=?',(library,)).fetchall()
    assert not db.execute(f'SELECT item_id FROM catalog_tree WHERE library=? AND item_id IS NOT NULL EXCEPT SELECT id FROM {table}',(library,)).fetchall()
assert db.execute("SELECT label FROM catalog_tree WHERE library='food' AND parent_id IS NULL ORDER BY node_id LIMIT 1").fetchone()==('Fast-Foods, Restaurants, Eating Out',)
assert db.execute("SELECT label FROM catalog_tree WHERE library='exercise' AND parent_id IS NULL ORDER BY node_id LIMIT 1").fetchone()==('*** Common Exercises',)
local.execute("INSERT INTO settings VALUES ('calorie_target',1500)")
local.execute("INSERT INTO exercises(day,name,minutes,calories) VALUES ('2026-11-28','Existing walk',20,80)")
local.executescript(schema) # run additive schema again as an upgrade
assert local.execute("SELECT value FROM settings WHERE key='calorie_target'").fetchone()==(1500,)
assert local.execute('SELECT minutes,calories FROM exercises').fetchone()==(20,80)
local.execute("INSERT INTO custom_exercises(name,rate) VALUES ('Test',4)")
assert local.execute('SELECT 20*rate FROM custom_exercises').fetchone()==(80,)
local.execute("INSERT INTO favorites VALUES (1,'CustomExercise')")
local.execute("DELETE FROM favorites WHERE food_id=1 AND kind='CustomExercise'")
local.execute('DELETE FROM custom_exercises WHERE id=1')
assert local.execute('SELECT count(*) FROM exercises').fetchone()==(1,)
for method in re.findall(r'\bSelectedItemChanged="([A-Za-z_][A-Za-z_0-9]*)"',markup):assert re.search(r'\b'+method+r'\s*\(',code),method
assert 'ActivityDragFormat' in code and 'AcceptsExercise' in code and 'TargetBars' in markup
assert 'FoodGrid' not in markup+code
print('PASS: v0.3 original hierarchy parent links, root ordering, leaf coverage, additive schema, preservation of existing entries/targets, custom exercise arithmetic and event references.')
# v0.3.1 library navigation and vector ribbon wiring.
ns={'w':'http://schemas.microsoft.com/winfx/2006/xaml/presentation','x':'http://schemas.microsoft.com/winfx/2006/xaml'}
name='{'+ns['x']+'}Name'
tree=ET.fromstring(markup)
nav=[e for e in tree.findall('.//w:RadioButton',ns) if e.get('GroupName')=='LibraryMode']
assert [e.get(name) for e in nav]==['RibbonFoods','RibbonExercise','RibbonCustomFoods','RibbonCustomExercises','RibbonSavedMeals','RibbonProblemFoods']
assert [e.get('Tag') for e in nav]==['0','1','2','3','4','5']
assert [e.get('IsChecked','false').lower() for e in nav]==['true','false','false','false','false','false']
assert all(e.get('Click')=='LibraryRibbon_Click' and e.get('Checked')=='LibraryRibbon_Checked' for e in nav)
assert 'LibraryTabs' not in markup+code and 'LibraryHeading' in markup+code
assert 'SetLibrary(2)' in code and 'SetLibrary(3)' in code and 'SetLibrary(1)' in code
assert all(e.get('{clr-namespace:NutritionDiary.Wpf}RibbonPresentation.Glyph') for e in nav)
appearance=next(e for e in tree.findall('.//w:Button',ns) if e.get(name)=='AppearanceButton')
assert appearance.get('Click')=='Appearance_Click' and appearance.get('{clr-namespace:NutritionDiary.Wpf}RibbonPresentation.Glyph')
assert len([e for e in tree.findall('.//w:TabControl',ns) if e.get(name)=='DiaryTabs'])==1
print('PASS: ribbon icons, six exclusive library selectors, navigation/event references, left diary tabs retained.')
# v0.3.2 dedicated calorie budget and display labels.
for filename in ['MainWindow.xaml','MainWindow.xaml.cs','ActivityDialog.cs','FoodDropDialog.cs']:
    assert not re.search(r'\bkcal\b', (p/filename).read_text(), re.I), filename
for control in ['CalorieBudgetAmount','CalorieBudgetBar','CalorieBudgetStatus']:
    assert control in markup and control in code
assert markup.index('x:Name="CalorieBudgetBar"') < markup.index('x:Name="TargetBars"')
assert 'RefreshCalorieBudget(n.Calories,S.Goal("calorie_target"),ex)' in code
assert 'for(int i=1;i<Goals.Length;i++)' in code
assert 'Math.Clamp(value!.Value/goal!.Value*100,0,100)' in code
assert 'EnergyBalance.Budget(baseGoal,active,pct)' in code and 'Math.Abs(goal!.Value-value!.Value)' in code
print('PASS: v0.3.2 separate calorie budget controls, order, refresh wiring, no kcal UI labels. Runtime behavior not tested.')

# v0.3.5 date header and edge-scroll static wiring.
controls={e.get(name):e for e in tree.iter() if e.get(name)}
assert controls['DiaryGrid'].get('VirtualizingPanel.ScrollUnit')=='Pixel'
assert controls['DiaryGrid'].get('FrozenColumnCount')=='1'
assert controls['Day'].tag.endswith('}Calendar') and controls['Day'].get('SelectedDatesChanged')=='DayChanged'
assert controls['DiaryCalendarPopup'].get('StaysOpen')=='False'
assert controls['CalendarButton'].get('Click')=='Calendar_Click'
assert 'DiaryDateLabel.Text=' in code and 'dddd, dd MMM yyyy' in code
assert 'dragScrollTimer.Tick += DragScrollTick' in code and 'dragScrollTimer.Start();DragDrop.DoDragDrop' in code
assert 'finally{StopDragScroll();dragging=false;}' in code
assert controls['DiaryGrid'].get('PreviewDrop')=='Diary_Drop'
assert 'void Diary_Drop' in code and 'var target = DiaryDropTarget(e);\n        StopDragScroll();' in code
assert 'scroll.ScrollToVerticalOffset' in code and 'GetCursorPos' in code
assert 'NutritionDiaryRebuilt' in store
print('PASS: v0.3.5 date and calendar wiring, drag timer lifecycle and scroll wiring, preserved local data path. Windows runtime not tested.')

# Ribbon branding and display controls.
logo=[e for e in tree.findall('.//w:Image',ns) if e.get('Source')=='Assets/caloriecontext-icon.png']
assert len(logo)==1 and logo[0].get('Height')=='42'
assert 'CatalogStatus' not in markup+code
assert 'Click="Help_Click"' in markup and 'Click="RibbonOptions_Click"' in markup
assert [e.get('Tag') for e in tree.findall('.//w:RadioButton',ns) if e.get('GroupName')=='RibbonTab']==['Home','Diary','Health','App']
version=ET.parse(p/'CalorieContext.Wpf.csproj').findtext('.//Version')
assert version and tree.get('Title')=='CalorieContext Nutrition Tracker & Health Diary'
print('PASS: larger ribbon logo, four ribbon tabs, display options, full window title, and version metadata.')
assert 'Click="UpdateCatalog_Click"' in markup and 'CatalogPath=Path.Combine(dir,"catalog.sqlite")' in store
assert 'Pooling=false' in store and 'store?.Dispose();store=null' in code
print('PASS: v0.4.1 updater button, persistent catalog path, connection lifecycle and XML wiring.')

engine=(p/'CatalogUpdater.cs').read_text(); dialog=(p/'CatalogUpdateDialog.cs').read_text(); project=(p/'CalorieContext.Wpf.csproj').read_text()
assert '.py' not in project and 'Process.Start' not in dialog and 'CatalogUpdater.RunAsync' in dialog
assert 'CancellationTokenSource' in dialog and 'Content="Cancel"' in dialog and 'ProgressBar' in dialog
assert 'File.Replace(stage,catalog,null)' in engine and 'PRAGMA integrity_check' in engine and 'PRAGMA foreign_key_check' in engine
assert 'diary.sqlite' not in engine and 'TextFieldParser' in engine and 'GZipStream' in engine
print('PASS: v0.4.2 static native updater wiring, no packaged Python runtime scripts, progress/cancel and staged catalog replacement. Native code execution NOT tested.')
