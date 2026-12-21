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
    public override void OnReceive(Context? context, Intent? intent) => HomeWidgets.Receive(this);
}

[BroadcastReceiver(Enabled = true, Exported = false, Label = "@string/cc_quick_title", Name = "com.lolliesoft.caloriecontext.QuickWidget")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/cc_quick_info")]
public sealed class QuickWidget : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => HomeWidgets.Receive(this);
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
        HomeWidgets.Receive(this, intent?.GetStringExtra("control"), intent?.GetIntExtra("stamp", -1) ?? -1);
    }
}

internal static class HomeWidgets
{
    internal const string Open = "com.lolliesoft.caloriecontext.OPEN_WIDGET";
    private const string VisibilityKey = "home_widget_show_totals";
    private static readonly object Gate = new();
    private static DashboardWaterChange? undo;
    private static NativeColor Argb(uint value) => new(unchecked((int)value));
    internal static bool ShowTotals => Preferences.Default.Get(VisibilityKey, false);

    internal static void Receive(BroadcastReceiver receiver, string? action = null, int stamp = -1)
    {
        var pending = receiver.GoAsync();
        _ = CompleteAsync();
        async Task CompleteAsync()
        {
            try { await RefreshAsync(action, stamp).ConfigureAwait(false); }
            finally { pending?.Finish(); }
        }
    }

    internal static Task RefreshAsync(string? action = null, int stamp = -1) => Task.Run(() =>
    {
        lock (Gate)
        {
            try { Update(NativeApp.Context, action, stamp); }
            catch (Exception ex) when (ex is Java.Lang.RuntimeException or InvalidOperationException or ArgumentException or IOException)
            {
                Android.Util.Log.Warn(nameof(HomeWidgets), "Could not refresh the home screen.");
            }
        }
    });

    private static void Update(Context context, string? action, int stamp)
    {
        using var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) return;
        using var daily = new ComponentName(context, Java.Lang.Class.FromType(typeof(DailyWidget)));
        using var quick = new ComponentName(context, Java.Lang.Class.FromType(typeof(QuickWidget)));
        int[] overviewIds = manager.GetAppWidgetIds(daily) ?? [];
        int[] shortcutIds = manager.GetAppWidgetIds(quick) ?? [];
        if (action is "show" or "hide") Preferences.Default.Set(VisibilityKey, action == "show");
        if (action == "hide") undo = null;
        if (overviewIds.Length == 0 && shortcutIds.Length == 0) { undo = null; return; }

        var today = DailyNavigation.Today;
        var diary = App.OpenDiary(context);
        bool ready = diary.DatabaseExists && !Preferences.Default.Get(DailyNavigation.WelcomeKey, false);
        bool visible = ShowTotals && overviewIds.Length > 0;
        HomeOverview? snapshot = null;
        WaterDay? water = null;
        string? notice = null;
        try
        {
            if (ready)
            {
                if (visible) snapshot = diary.ReadHomeOverview(today);
                water = snapshot?.Water ?? diary.ReadWaterDay(today);
                if (undo is { } prior && (prior.Day != today || !prior.After.Entries.SequenceEqual(water.Entries))) undo = null;
                if (action is "drink" or "undo")
                {
                    if (stamp != Preferences.Default.Get("home_widget_revision", 0) || Preferences.Default.Get("home_widget_day", -1) != today.DayNumber)
                        notice = "Refreshed. Tap again to log water.";
                    else if (action == "undo")
                    {
                        notice = undo != null && diary.UndoWaterStep(undo) ? "Water entry undone" : "Water log changed. Review it in CalorieContext.";
                        undo = null;
                    }
                    else if (Preferences.Default.Get("home_widget_quick_ml", 0) != water.Unit.QuickAmount())
                        notice = "Water units changed. Tap again.";
                    else
                    {
                        undo = diary.StepWater(today, true, TimeOnly.FromDateTime(DateTime.Now), water);
                        notice = undo?.Message ?? "Water log changed. Tap again.";
                    }
                    water = diary.ReadWaterDay(today);
                    if (snapshot != null) snapshot = snapshot with { Water = water };
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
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
        Preferences.Default.Set("home_widget_day", today.DayNumber);
        Preferences.Default.Set("home_widget_quick_ml", water?.Unit.QuickAmount() ?? 0);
        int revision = Preferences.Default.Get("home_widget_revision", 0) + 1;
        Preferences.Default.Set("home_widget_revision", revision);
        if (overviewIds.Length > 0)
        {
            using var view = new RemoteViews(context.PackageName, Resource.Layout.cc_daily_widget);
            view.SetInt(Resource.Id.cc_frame, "setBackgroundResource", surface);
            view.SetImageViewResource(Resource.Id.cc_logo, palette.LogoId);
            view.SetTextViewText(Resource.Id.cc_title, $"CalorieContext · {today:MMM d}");
            view.SetTextColor(Resource.Id.cc_title, accent);
            Launch(view, Resource.Id.cc_title, "today");
            Launch(view, Resource.Id.cc_logo, "today");
            Launch(view, Resource.Id.cc_body, "today");
            view.SetViewVisibility(Resource.Id.cc_body, snapshot == null ? Visibility.Gone : Visibility.Visible);
            view.SetViewVisibility(Resource.Id.cc_message, snapshot == null ? Visibility.Visible : Visibility.Gone);
            view.SetViewVisibility(Resource.Id.cc_privacy, snapshot == null ? Visibility.Gone : Visibility.Visible);
            view.SetInt(Resource.Id.cc_privacy, "setColorFilter", accent.ToArgb());
            Action(view, Resource.Id.cc_privacy, "hide");
            view.SetInt(Resource.Id.cc_refresh, "setColorFilter", accent.ToArgb());
            view.SetInt(Resource.Id.cc_undo, "setColorFilter", accent.ToArgb());
            Action(view, Resource.Id.cc_refresh, "refresh");
            if (snapshot != null)
            {
                view.SetTextViewText(Resource.Id.cc_energy, snapshot.Calories);
                view.SetTextViewText(Resource.Id.cc_caption, snapshot.Caption);
                view.SetTextColor(Resource.Id.cc_energy, ink);
                view.SetTextColor(Resource.Id.cc_caption, ink);
                var arc = snapshot.Energy.State switch
                {
                    EnergyState.Over => Argb(0xFFE04454u),
                    EnergyState.Near => Argb(0xFFE6AE24u),
                    _ => accent
                };
                Meter(view, Resource.Id.cc_ring, snapshot.Energy.Fraction, arc, track, true);
                Macro(Resource.Id.cc_protein_title, Resource.Id.cc_protein, Resource.Id.cc_protein_progress, snapshot.Food.Protein, 0xFF269782u);
                Macro(Resource.Id.cc_carbs_title, Resource.Id.cc_carbs, Resource.Id.cc_carbs_progress, snapshot.Food.Carbs, 0xFFE0A339u);
                Macro(Resource.Id.cc_fat_title, Resource.Id.cc_fat, Resource.Id.cc_fat_progress, snapshot.Food.Fat, 0xFFA769A9u);
                void Macro(int title, int value, int bar, DiaryProgress progress, uint color)
                {
                    view.SetTextColor(title, ink);
                    view.SetTextColor(value, ink);
                    view.SetTextViewText(value, HomeOverview.Macro(progress));
                    Meter(view, bar, progress.Fraction ?? 0, Argb(color), track, false);
                }
            }
            else
            {
                view.SetTextColor(Resource.Id.cc_message, accent);
                view.SetTextViewText(Resource.Id.cc_message, water == null ? "Open CalorieContext" : "Show today’s totals");
                if (water != null) Action(view, Resource.Id.cc_message, "show");
                else Launch(view, Resource.Id.cc_message, "today");
            }
            SetActions(view, false);
            manager.UpdateAppWidget(overviewIds, view);
        }
        if (shortcutIds.Length > 0)
        {
            using var strip = new RemoteViews(context.PackageName, Resource.Layout.cc_quick_widget);
            strip.SetInt(Resource.Id.cc_frame, "setBackgroundResource", surface);
            SetActions(strip, true);
            manager.UpdateAppWidget(shortcutIds, strip);
        }

        void SetActions(RemoteViews views, bool shortcuts)
        {
            int StyleButton(int label, int tile, int icon)
            {
                var target = shortcuts ? tile : label;
                views.SetInt(target, "setBackgroundResource", button);
                views.SetTextColor(label, accent);
                if (shortcuts) views.SetInt(icon, "setColorFilter", accent.ToArgb());
                return target;
            }
            var undoButton = shortcuts ? StyleButton(Resource.Id.cc_undo, Resource.Id.cc_undo_tile, Resource.Id.cc_undo_icon)
                : Resource.Id.cc_undo;
            views.SetViewVisibility(undoButton, undo != null ? Visibility.Visible : Visibility.Gone);
            if (undo != null) Action(views, undoButton, "undo");
            Launch(views, StyleButton(Resource.Id.cc_food, Resource.Id.cc_food_tile, Resource.Id.cc_food_icon), "food");
            Launch(views, StyleButton(Resource.Id.cc_scan, Resource.Id.cc_scan_tile, Resource.Id.cc_scan_icon), "scan");
            var drinkButton = StyleButton(Resource.Id.cc_water, Resource.Id.cc_water_tile, Resource.Id.cc_water_icon);
            if (water == null) Launch(views, drinkButton, "water");
            else
            {
                var amount = water.Unit.Format(water.Unit.QuickAmount());
                views.SetTextViewText(Resource.Id.cc_water, !shortcuts && snapshot != null
                    ? $"{snapshot.WaterTotal} +" : $"+ {amount}");
                views.SetContentDescription(drinkButton, $"Add {amount} of water");
                Action(views, drinkButton, "drink");
            }
            if (!shortcuts) return;
            Launch(views, StyleButton(Resource.Id.cc_check, Resource.Id.cc_check_tile, Resource.Id.cc_check_icon), "check");
        }

        void Launch(RemoteViews views, int id, string destination)
        {
            using var launch = new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
            launch.PutExtra(Open, destination);
            using var pending = PendingIntent.GetActivity(context, id, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            views.SetOnClickPendingIntent(id, pending);
        }

        void Action(RemoteViews views, int id, string operation)
        {
            using var intent = new Intent(context, typeof(WidgetActions));
            intent.SetAction(context.PackageName + ".widget." + operation);
            intent.PutExtra("control", operation);
            intent.PutExtra("stamp", revision);
            using var pending = PendingIntent.GetBroadcast(context, id, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            views.SetOnClickPendingIntent(id, pending);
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
