using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using Microsoft.Data.Sqlite;
using NativeApp = Android.App.Application;
using NativeColor = Android.Graphics.Color;
using NativeBitmap = Android.Graphics.Bitmap;
using NativePaint = Android.Graphics.Paint;
using Visibility = Android.Views.ViewStates;

namespace CalorieContext.Mobile;

[BroadcastReceiver(Enabled = true, Exported = false, Label = "@string/cc_daily_title", Name = "com.lolliesoft.caloriecontext.DailyWidget")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/cc_daily_info")]
public sealed class DailyWidget : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => HomeWidgets.Receive(this, intent);
}

[BroadcastReceiver(Enabled = true, Exported = false, Label = "@string/cc_quick_title", Name = "com.lolliesoft.caloriecontext.QuickWidget")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/cc_quick_info")]
public sealed class QuickWidget : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => HomeWidgets.Receive(this, intent);
}

[BroadcastReceiver(Enabled = true, Exported = false, Label = "@string/cc_compact_title", Name = "com.lolliesoft.caloriecontext.CompactWidget")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/cc_compact_info")]
public sealed class CompactWidget : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => HomeWidgets.Receive(this, intent);
}

// Only explicit immutable PendingIntents issued to the launcher can request an edit.
// The exported main activity can navigate, but never writes food or water on launch.
[BroadcastReceiver(Enabled = true, Exported = false, Name = "com.lolliesoft.caloriecontext.WidgetActions")]
[IntentFilter([Intent.ActionDateChanged, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged,
    Intent.ActionMyPackageReplaced, Intent.ActionBootCompleted])]
public sealed class WidgetActions : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action is Intent.ActionTimeChanged or Intent.ActionTimezoneChanged) TimeZoneInfo.ClearCachedData();
        HomeWidgets.Receive(this, intent);
    }
}

internal static class HomeWidgets
{
    internal const string Open = "com.lolliesoft.caloriecontext.OPEN_WIDGET";
    private const string VisibilityKey = "home_widget_show_totals";
    private static readonly object Gate = new();
    private static DashboardWaterChange? undo;
    private static NativeColor Argb(uint value) => new(unchecked((int)value));
    internal static void Receive(BroadcastReceiver receiver, Intent? intent)
    {
        var pending = receiver.GoAsync();
        string? operation = intent?.GetStringExtra("control");
        int id = intent?.GetIntExtra("instance", -1) ?? -1;
        var tap = new WidgetTap(Extra("stamp"), Extra("day"), Extra("unit"), Extra("amount"));
        int Extra(string key) => intent?.GetIntExtra(key, -1) ?? -1;
        int deleted = intent?.Action == AppWidgetManager.ActionAppwidgetDeleted
            ? intent.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, -1) : -1;
        _ = CompleteAsync();
        async Task CompleteAsync()
        {
            try
            {
                var update = operation != null || deleted > 0
                    ? RunUpdateAsync(operation, id, tap, deleted) : RefreshAsync();
                await update.ConfigureAwait(false);
            }
            finally { pending?.Finish(); }
        }
    }

    private static IEnumerable<WidgetInstance> Instances(Context context, AppWidgetManager manager)
    {
        foreach (var (kind, type) in new[] { (HomeWidgetKind.Daily, typeof(DailyWidget)),
            (HomeWidgetKind.Quick, typeof(QuickWidget)), (HomeWidgetKind.Compact, typeof(CompactWidget)) })
        {
            using var component = new ComponentName(context, Java.Lang.Class.FromType(type));
            foreach (int id in manager.GetAppWidgetIds(component) ?? [])
            {
                using var options = manager.GetAppWidgetOptions(id);
                bool landscape = context.Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;
                int width = options?.GetInt(landscape ? "appWidgetMaxWidth" : "appWidgetMinWidth") ?? 0;
                int height = options?.GetInt(landscape ? "appWidgetMinHeight" : "appWidgetMaxHeight") ?? 0;
                yield return new(id, kind, width, height);
            }
        }
    }

    private static WidgetOptions Read(WidgetInstance item) => WidgetOptions.Decode(Preferences.Default.Get(item.Key, ""));

    private static (WidgetInstance Item, WidgetOptions Options)[] Installed(Context context, AppWidgetManager manager)
    {
        var items = Instances(context, manager).ToArray();
        // Migrate the old global opt-in once, only for existing Daily widgets.
        if (Preferences.Default.ContainsKey(VisibilityKey))
        {
            if (Preferences.Default.Get(VisibilityKey, false))
                foreach (var item in items.Where(i => i.Kind == HomeWidgetKind.Daily && !Preferences.Default.ContainsKey(i.Key)))
                    Preferences.Default.Set(item.Key, new WidgetOptions { Totals = true }.Encode());
            Preferences.Default.Remove(VisibilityKey);
        }
        return items.Select(i => (i, Read(i))).ToArray();
    }

    internal static Task<((WidgetInstance Item, WidgetOptions Options)[] Items, WaterUnit Unit)> SettingsAsync() => Task.Run(() =>
    {
        lock (Gate)
        {
            var context = NativeApp.Context;
            using var manager = AppWidgetManager.GetInstance(context) ?? throw new InvalidOperationException();
            var diary = App.OpenDiary(context);
            return (Installed(context, manager), diary.ReadWaterDay(DailyNavigation.Today).Unit);
        }
    });

    internal static Task<bool> SaveAsync(WidgetInstance item, WidgetOptions before, WidgetOptions after) => Task.Run(() =>
    {
        lock (Gate)
        {
            var context = NativeApp.Context;
            using var manager = AppWidgetManager.GetInstance(context) ?? throw new InvalidOperationException();
            if (!Instances(context, manager).Any(i => i.Key == item.Key) || Read(item).Encode() != before.Encode()) return false;
            Preferences.Default.Set(item.Key, after.Encode());
            Update(context, null, -1, default);
            return true;
        }
    });

    private static readonly object RefreshGate = new();
    private static Task? scheduled;

    internal static Task RefreshAsync()
    {
        // Multiple providers can receive the same system broadcast. Each pending receiver
        // still awaits completion. Never combine a user's tap or an instance deletion.
        lock (RefreshGate) return scheduled ??= RefreshSoonAsync();
    }

    private static async Task RefreshSoonAsync()
    {
        await Task.Delay(180).ConfigureAwait(false);
        lock (RefreshGate) scheduled = null;
        await RunUpdateAsync(null, -1, default, -1).ConfigureAwait(false);
    }

    private static Task RunUpdateAsync(string? action, int id, WidgetTap tap, int deleted) => Task.Run(() =>
    {
        lock (Gate)
        {
            try
            {
                if (deleted > 0)
                    foreach (var kind in Enum.GetValues<HomeWidgetKind>())
                        Preferences.Default.Remove(new WidgetInstance(deleted, kind, 0, 0).Key);
                Update(NativeApp.Context, action, id, tap);
            }
            catch (Exception ex) when (ex is Java.Lang.RuntimeException or InvalidOperationException or ArgumentException or IOException)
            {
                Android.Util.Log.Warn(nameof(HomeWidgets), "Could not refresh the home screen.");
            }
        }
    });

    private static void Update(Context context, string? action, int widgetId, WidgetTap tap)
    {
        using var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) return;
        var installed = Installed(context, manager);
        if (installed.Length == 0) { undo = null; return; }
        var selected = Array.FindIndex(installed, pair => pair.Item.Id == widgetId);
        int previous = Preferences.Default.Get("home_widget_revision", 0);
        var today = DailyNavigation.Today;
        if (selected >= 0 && (action == "hide" || action == "show" && tap.Current(previous, today)))
        {
            var (target, settings) = installed[selected];
            var changed = settings with { Totals = action == "show" };
            Preferences.Default.Set(target.Key, changed.Encode());
            installed[selected] = (target, changed);
        }
        var diary = App.OpenDiary(context);
        bool ready = diary.DatabaseExists && !Preferences.Default.Get(DailyNavigation.WelcomeKey, false);
        var access = PremiumAccess.Current;
        var needs = WidgetOptions.Requirements(installed);
        HomeOverview? snapshot = null;
        WaterDay? water = null;
        string? notice = null;
        try
        {
            // Private widgets without a water action and food-only shortcuts
            // can redraw after a clock, size or theme change without opening SQLite.
            if (!ready || !needs.Water) undo = null;
            else
            {
                if (needs.Totals) snapshot = diary.ReadHomeOverview(today);
                water = snapshot?.Water ?? diary.ReadWaterDay(today);
                if (!WidgetTap.CanUndo(undo, water, access)) undo = null;
                if (action is "drink" or "undo")
                {
                    // The read may straddle midnight or the end of the trial.
                    var now = DateTime.Now;
                    access = PremiumAccess.Current;
                    if (!access.Allows(PremiumFeature.Diary))
                    {
                        undo = null;
                        notice = "Diary is read-only. Open CalorieContext to review Premium.";
                    }
                    else if (selected < 0 || !tap.CanEdit(previous, DateOnly.FromDateTime(now), water,
                        installed[selected].Item, installed[selected].Options, access))
                        notice = action == "undo" ? "Refreshed. Review water before undoing." : "Refreshed. Tap again to log water.";
                    else if (action == "undo")
                    {
                        notice = undo != null && diary.UndoWaterStep(undo) ? "Water entry undone" : "Water log changed. Review it in CalorieContext.";
                        undo = null;
                    }
                    else
                    {
                        undo = diary.StepWater(today, true, TimeOnly.FromDateTime(now), water, tap.AmountMl);
                        notice = undo?.Message ?? "Water log changed. Tap again.";
                    }
                    water = diary.ReadWaterDay(today);
                    if (snapshot != null) snapshot = snapshot with { Water = water };
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            ready = false;
            snapshot = null;
            water = null;
            undo = null;
            notice = "Open CalorieContext to review your diary.";
        }
        if (notice != null && action != null)
            MainThread.BeginInvokeOnMainThread(() => Toast.MakeText(context, notice, ToastLength.Short)?.Show());

        var palette = LauncherIcons.GetPalette();
        bool dark = Preferences.Default.Get(App.AppearanceModeKey, "") switch
        {
            nameof(AppTheme.Dark) => true,
            nameof(AppTheme.Light) => false,
            _ => (context.Resources?.Configuration?.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes
        };
        int colorId = dark ? (palette.LightTile ? palette.BackgroundId : palette.RingId)
            : (palette.LightTile ? palette.PrimaryId : palette.BackgroundId);
        var accent = new NativeColor(context.GetColor(colorId));
        var ink = Argb(dark ? 0xFFE8F4FBu : 0xFF182D3Fu);
        var track = Argb(dark ? 0xFF405865u : 0xFFDDE8EFu);
        var button = dark ? Resource.Drawable.cc_widget_button_dark : Resource.Drawable.cc_widget_button;
        int surface = dark ? Resource.Drawable.cc_widget_night : Resource.Drawable.cc_widget_day;
        bool readOnly = ready && !access.Allows(PremiumFeature.Diary);
        int revision = previous is > 0 and < int.MaxValue ? previous + 1 : 1;
        Preferences.Default.Set("home_widget_revision", revision);
        float fontScale = context.Resources?.Configuration?.FontScale ?? 1f;
        foreach (var (item, prefs) in installed)
        {
            bool quick = item.Kind == HomeWidgetKind.Quick, compact = item.Compact;
            bool totals = !quick && prefs.Totals && snapshot != null;
            int layout = quick ? Resource.Layout.cc_quick_widget :
                compact ? Resource.Layout.cc_compact_widget : Resource.Layout.cc_daily_widget;
            using var view = new RemoteViews(context.PackageName, layout);
            view.SetInt(Resource.Id.cc_frame, "setBackgroundResource", surface);
            if (quick && readOnly)
            {
                // Keep the widget useful without advertising edits when history is read-only.
                Show(Resource.Id.cc_food_tile, true);
                Show(Resource.Id.cc_water_tile, false);
                Show(Resource.Id.cc_scan_tile, false);
                Show(Resource.Id.cc_check_tile, false);
                Show(Resource.Id.cc_undo_tile, false);
                Show(Resource.Id.cc_food, true);
                StyleButton(Resource.Id.cc_food, Resource.Id.cc_food_tile);
                view.SetImageViewResource(Resource.Id.cc_food_icon, Resource.Drawable.cc_w_food);
                Tint(Resource.Id.cc_food_icon);
                view.SetTextViewText(Resource.Id.cc_food, "Diary history");
                view.SetContentDescription(Resource.Id.cc_food_tile, "Open read-only diary history");
                Launch(Resource.Id.cc_food_tile, "today");
            }
            else if (quick)
            {
                int[] tiles = [Resource.Id.cc_food_tile, Resource.Id.cc_water_tile, Resource.Id.cc_scan_tile, Resource.Id.cc_check_tile];
                int[] labels = [Resource.Id.cc_food, Resource.Id.cc_water, Resource.Id.cc_scan, Resource.Id.cc_check];
                int[] icons = [Resource.Id.cc_food_icon, Resource.Id.cc_water_icon, Resource.Id.cc_scan_icon, Resource.Id.cc_check_icon];
                int[] images = [Resource.Drawable.cc_w_food, Resource.Drawable.cc_w_water, Resource.Drawable.cc_w_scan, Resource.Drawable.cc_w_check];
                bool withUndo = undo != null && prefs.HasWater(item);
                bool iconsOnly = item.IconsOnly(prefs.Actions.Length + (withUndo ? 1 : 0), fontScale);
                for (int i = 0; i < tiles.Length; i++)
                {
                    Show(tiles[i], i < prefs.Actions.Length);
                    if (i >= prefs.Actions.Length) continue;
                    var choice = prefs.Actions[i];
                    var title = WidgetOptions.Label(choice);
                    Tile(tiles[i], labels[i], icons[i], images[(int)choice], title);
                    if (choice == WidgetAction.Water) Drink(tiles[i], labels[i]);
                    else Launch(tiles[i], choice.ToString().ToLowerInvariant());
                }
                Show(Resource.Id.cc_undo_tile, withUndo);
                if (withUndo)
                {
                    Tile(Resource.Id.cc_undo_tile, Resource.Id.cc_undo, Resource.Id.cc_undo_icon, Resource.Drawable.cc_w_undo, "Undo");
                    Action(Resource.Id.cc_undo_tile, "undo");
                }
                void Tile(int tile, int label, int icon, int image, string title)
                {
                    StyleButton(label, tile);
                    Show(label, !iconsOnly);
                    view.SetImageViewResource(icon, image);
                    Tint(icon);
                    view.SetTextViewText(label, title);
                    view.SetContentDescription(tile, title);
                }
            }
            else
            {
                view.SetTextViewText(Resource.Id.cc_title, compact ? $"{today:MMM d}" : $"CalorieContext · {today:MMM d}");
                view.SetContentDescription(Resource.Id.cc_title, $"Open CalorieContext, {today:D}");
                view.SetTextColor(Resource.Id.cc_title, accent);
                Launch(Resource.Id.cc_title, "today");
                Launch(Resource.Id.cc_body, "today");
                view.SetContentDescription(Resource.Id.cc_body, totals ? snapshot!.Summary(prefs, compact) : "");
                Show(Resource.Id.cc_body, totals);
                Show(Resource.Id.cc_message, !totals);
                Show(Resource.Id.cc_privacy, totals);
                Tint(Resource.Id.cc_privacy);
                Action(Resource.Id.cc_privacy, "hide");
                Tint(Resource.Id.cc_refresh);
                Action(Resource.Id.cc_refresh, "refresh");
                Show(Resource.Id.cc_refresh, item.FitsRefresh(undo != null && prefs.Water, fontScale));
                Tint(Resource.Id.cc_undo);
                Show(Resource.Id.cc_undo, undo != null && prefs.Water);
                if (undo != null && prefs.Water) Action(Resource.Id.cc_undo, "undo");
                if (totals && snapshot != null)
                {
                    var (number, caption) = snapshot.Display(prefs.Consumed);
                    view.SetTextViewText(Resource.Id.cc_energy, number);
                    view.SetTextViewText(Resource.Id.cc_caption, caption);
                    view.SetTextColor(Resource.Id.cc_energy, ink);
                    view.SetTextColor(Resource.Id.cc_caption, ink);
                    view.SetTextViewTextSize(Resource.Id.cc_energy, (int)Android.Util.ComplexUnitType.Sp,
                        item.Short || number.Length > 5 ? 13 : item.Height >= 180 ? 19 : 16);
                    var arc = snapshot.Energy.State switch
                    {
                        EnergyState.Over => Argb(0xFFE04454u),
                        EnergyState.Near => Argb(0xFFE6AE24u),
                        _ => accent
                    };
                    bool side = item.SideRing(number, caption, fontScale, prefs.Water);
                    Show(Resource.Id.cc_ring, !side);
                    Show(Resource.Id.cc_side_ring, side);
                    Meter(view, side ? Resource.Id.cc_side_ring : Resource.Id.cc_ring, snapshot.Energy.Fraction, arc, track, true);
                    if (!compact)
                    {
                        Show(Resource.Id.cc_macros, prefs.Protein || prefs.Carbs || prefs.Fat);
                        Macro(prefs.Protein, Resource.Id.cc_row_protein, Resource.Id.cc_protein_title, Resource.Id.cc_protein, Resource.Id.cc_protein_progress, snapshot.Food.Protein, 0xFF269782u);
                        Macro(prefs.Carbs, Resource.Id.cc_row_carbs, Resource.Id.cc_carbs_title, Resource.Id.cc_carbs, Resource.Id.cc_carbs_progress, snapshot.Food.Carbs, 0xFFE0A339u);
                        Macro(prefs.Fat, Resource.Id.cc_row_fat, Resource.Id.cc_fat_title, Resource.Id.cc_fat, Resource.Id.cc_fat_progress, snapshot.Food.Fat, 0xFFA769A9u);
                    }
                }
                else
                {
                    view.SetTextColor(Resource.Id.cc_message, accent);
                    view.SetTextViewText(Resource.Id.cc_message, !ready ? "Open app" : compact ? "Show totals" : "Show today’s totals");
                    if (ready) Action(Resource.Id.cc_message, "show");
                    else Launch(Resource.Id.cc_message, "today");
                }

                if (compact)
                {
                    bool meter = totals && prefs.Water && water?.GoalRatio != null;
                    Show(Resource.Id.cc_water_meter, meter);
                    if (meter) Meter(view, Resource.Id.cc_water_meter, water!.GoalRatio!.Value, Argb(0xFF23A8DCu), track, false);
                }
                else
                {
                    view.SetImageViewResource(Resource.Id.cc_logo, palette.LogoId);
                    Launch(Resource.Id.cc_logo, "today");
                    Show(Resource.Id.cc_scan, !readOnly);
                    view.SetTextViewText(Resource.Id.cc_food, readOnly ? "Diary history" : "+ Log food");
                    StyleButton(Resource.Id.cc_food, Resource.Id.cc_food);
                    StyleButton(Resource.Id.cc_scan, Resource.Id.cc_scan);
                    Launch(Resource.Id.cc_food, readOnly ? "today" : "food");
                    Launch(Resource.Id.cc_scan, "scan");
                }
                bool showWater = prefs.Water && (!readOnly || totals);
                Show(Resource.Id.cc_water, showWater);
                if (showWater)
                {
                    StyleButton(Resource.Id.cc_water, Resource.Id.cc_water);
                    Drink(Resource.Id.cc_water, Resource.Id.cc_water);
                }
            }
            manager.UpdateAppWidget(item.Id, view);

            void Macro(bool enabled, int row, int title, int value, int bar, DiaryProgress progress, uint color)
            {
                Show(row, enabled);
                if (!enabled) return;
                view.SetTextColor(title, ink);
                view.SetTextColor(value, ink);
                view.SetTextViewText(value, HomeOverview.Macro(progress));
                Show(bar, progress.Fraction.HasValue);
                if (progress.Fraction is double fraction)
                    Meter(view, bar, fraction, Argb(progress.OverTarget ? 0xFFE04454u : color), track, false);
            }
            void Show(int id, bool show) => view.SetViewVisibility(id, show ? Visibility.Visible : Visibility.Gone);
            void Tint(int id) => view.SetInt(id, "setColorFilter", accent.ToArgb());
            void StyleButton(int label, int tile)
            {
                view.SetInt(tile, "setBackgroundResource", button);
                view.SetTextColor(label, accent);
            }
            void Drink(int tile, int label)
            {
                if (water == null || readOnly)
                {
                    // RemoteViews can reuse the last visible label, including a private total.
                    view.SetTextViewText(label, totals ? snapshot!.WaterTotal : "Water");
                    view.SetContentDescription(tile, totals ? snapshot!.WaterSummary + ". Open diary history" : "Open water log");
                    Launch(tile, readOnly ? "today" : "water");
                    return;
                }
                var amount = water.Unit.Format(prefs.Amount(water.Unit));
                view.SetTextViewText(label, totals ? $"{snapshot!.WaterTotal} +" : $"+ {amount}");
                view.SetContentDescription(tile, (totals ? snapshot!.WaterSummary + ". " : "") + $"Add {amount} of water");
                Action(tile, "drink");
            }
            void Launch(int id, string destination)
            {
                using var launch = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
                launch.SetAction(context.PackageName + ".widget.open." + destination);
                launch.PutExtra(Open, destination);
                using var pending = PendingIntent.GetActivity(context, id, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
                view.SetOnClickPendingIntent(id, pending);
            }
            void Action(int id, string operation)
            {
                using var intent = new Intent(context, typeof(WidgetActions));
                // Distinct identities keep an old launcher tap from using another instance's serving or a newer revision.
                intent.SetAction($"{context.PackageName}.widget.{operation}.{item.Id}.{revision}");
                intent.PutExtra("control", operation);
                intent.PutExtra("instance", item.Id);
                intent.PutExtra("stamp", revision);
                intent.PutExtra("day", today.DayNumber);
                if (water != null && operation is "drink" or "undo")
                {
                    intent.PutExtra("unit", (int)water.Unit);
                    intent.PutExtra("amount", prefs.Amount(water.Unit));
                }
                using var pending = PendingIntent.GetBroadcast(context, id, intent, PendingIntentFlags.Immutable);
                view.SetOnClickPendingIntent(id, pending);
            }
        }
    }

    private static void Meter(RemoteViews view, int id, double fraction, NativeColor fill, NativeColor track, bool ring)
    {
        using var image = NativeBitmap.CreateBitmap(224, ring ? 224 : 6, NativeBitmap.Config.Argb8888!);
        using var canvas = new Android.Graphics.Canvas(image);
        using var paint = new NativePaint(Android.Graphics.PaintFlags.AntiAlias) { Color = track };
        var amount = (float)Math.Clamp(fraction, 0, 1);
        if (ring)
        {
            paint.SetStyle(NativePaint.Style.Stroke!);
            paint.StrokeWidth = 15;
            paint.StrokeCap = NativePaint.Cap.Round;
            canvas.DrawCircle(112, 112, 101, paint);
            paint.Color = fill;
            if (amount > 0) canvas.DrawArc(11, 11, 213, 213, -90, 360 * amount, false, paint);
        }
        else
        {
            canvas.DrawRoundRect(0, 0, 224, 6, 3, 3, paint);
            paint.Color = fill;
            if (amount > 0) canvas.DrawRoundRect(0, 0, 224 * amount, 6, 3, 3, paint);
        }
        view.SetImageViewBitmap(id, image);
    }
}
