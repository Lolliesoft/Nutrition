using Android.Content;
using Android.Content.PM;
using Android.Health.Connect;
using Android.Health.Connect.DataTypes;
using Android.OS;
using Android.Runtime;
using Java.Time;
using System.Runtime.Versioning;
using AndroidApp = Android.App.Application;
using Energy = Android.Health.Connect.DataTypes.Units.Energy;
using Length = Android.Health.Connect.DataTypes.Units.Length;
using JObject = Java.Lang.Object;

namespace CalorieContext.Mobile;

internal static class HealthPlatform
{
    internal static ConnectedHealth CreateConnection()
    {
        var provider = new AndroidHealthConnect();
        return new(provider, provider.InitialSelection);
    }
}

internal sealed partial class AndroidHealthConnect : IHealthDataProvider
{
    private const string Garmin = "com.garmin.android.apps.connectmobile";
    public string Name => "Health Connect";
    public string Privacy => HealthPrivacyActivity.Policy;
    public string UnavailableMessage => "This feature requires Health Connect on Android 14 or newer.";

    internal string InitialSelection()
    {
        const string legacyKey = "health_connect_garmin";
        bool? legacy = Preferences.Default.ContainsKey(legacyKey) ? Preferences.Default.Get(legacyKey, false) : null;
        return HealthSources.InitialSelection(legacy, HealthMeasureInfo.All.Any(Allowed), Garmin);
    }

    public HealthSource Resolve(string id)
    {
        // Phone step sources can include a device-specific suffix. Never display that identifier.
        string label = id switch
        {
            Garmin => "Garmin Connect",
            "com.sec.android.app.shealth" => "Samsung Health",
            "com.google.android.apps.fitness" => "Google Fit",
            "android" => "Android phone",
            _ when id.StartsWith("com.android.healthconnect.phone.", StringComparison.Ordinal) => "Android phone",
            _ => ApplicationLabel(id)
        };
        return new(id, label);
    }

    private static string ApplicationLabel(string id)
    {
        // Resolve only an observed origin. A writer can be uninstalled or hidden by package visibility.
        if (!OperatingSystem.IsAndroidVersionAtLeast(34) || AndroidApp.Context.PackageManager is not { } pm)
            return id;
        try
        {
            using var flags = PackageManager.ApplicationInfoFlags.Of(0);
            using var info = pm.GetApplicationInfo(id, flags);
            if (info != null && pm.GetApplicationLabel(info)?.Trim() is { Length: > 0 } label) return label;
        }
        catch (Java.Lang.Exception) { }
        return id;
    }

    private static string PermissionName(HealthMeasure metric) => "android.permission.health.READ_" + (metric switch
    {
        HealthMeasure.Steps => "STEPS",
        HealthMeasure.Distance => "DISTANCE",
        HealthMeasure.ActiveEnergy => "ACTIVE_CALORIES_BURNED",
        HealthMeasure.HeartRate => "HEART_RATE",
        HealthMeasure.Sleep => "SLEEP",
        HealthMeasure.Weight => "WEIGHT",
        HealthMeasure.BodyFat => "BODY_FAT",
        HealthMeasure.RestingHeartRate => "RESTING_HEART_RATE",
        HealthMeasure.BloodPressure => "BLOOD_PRESSURE",
        HealthMeasure.BloodGlucose => "BLOOD_GLUCOSE",
        _ => throw new ArgumentOutOfRangeException(nameof(metric))
    });

    public bool Available
    {
        get
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(34)) return false;
            try { return Manager != null; }
            catch (Java.Lang.Exception) { return false; }
        }
    }

    [SupportedOSPlatform("android34.0")]
    private static HealthConnectManager? Manager =>
        AndroidApp.Context.GetSystemService(Java.Lang.Class.FromType(typeof(HealthConnectManager)))?.JavaCast<HealthConnectManager>();

    public bool Allowed(HealthMeasureInfo info) => OperatingSystem.IsAndroidVersionAtLeast(34)
        && AndroidApp.Context.CheckSelfPermission(PermissionName(info.Metric)) == Permission.Granted;

    public Task RequestAsync() => RequestTypesAsync(HealthMeasureInfo.Base);
    public Task RequestVitalsAsync() => RequestTypesAsync(HealthMeasureInfo.Vitals);

    private static async Task RequestTypesAsync(HealthMeasureInfo[] types)
    {
        try { await new ReadPermissions(types).RequestAsync(); }
        catch (Java.Lang.Exception error) { throw new IOException("Unable to request Health Connect access.", error); }
    }

    private sealed class ReadPermissions(HealthMeasureInfo[] types) : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            types.Select(info => (PermissionName(info.Metric), true)).ToArray();
    }

    public bool Manage()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34) || Platform.CurrentActivity is not { } activity) return false;
        // MANAGE_HEALTH_PERMISSIONS is reserved for the system permission controller.
        // Older Health Connect modules only expose the Health Connect home screen.
        foreach (string action in new[] { "android.health.connect.action.SHOW_HEALTH_PERMISSIONS",
                                          "android.health.connect.action.HEALTH_HOME_SETTINGS" })
        {
            try
            {
                using var intent = new Intent(action);
                intent.PutExtra(Intent.ExtraPackageName, activity.PackageName);
                activity.StartActivity(intent);
                return true;
            }
            catch (Exception error) when (error is ActivityNotFoundException or Java.Lang.SecurityException) { }
        }
        return false;
    }

    public async Task<HealthValue?> ReadAsync(HealthMeasure metric, HealthDay day, string? sourceId, CancellationToken token)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34)) throw new IOException(UnavailableMessage);
        try { return await ReadValueAsync(metric, day, sourceId, token).ConfigureAwait(false); }
        catch (Exception error) when (error is Java.Lang.Exception or InvalidCastException)
        {
            throw new IOException("Health Connect could not read this measurement.", error);
        }
    }

    [SupportedOSPlatform("android34.0")]
    private static TimeInstantRangeFilter Window(HealthDay range)
    {
        using var start = Instant.OfEpochMilli(range.Start.ToUnixTimeMilliseconds());
        using var end = Instant.OfEpochMilli(range.End.ToUnixTimeMilliseconds());
        using var times = new TimeInstantRangeFilter.Builder();
        return times.SetStartTime(start).SetEndTime(end).Build();
    }

    public async Task<HealthSourceBatch> FindSourcesAsync(HealthMeasure metric, HealthDay range, CancellationToken token)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34)) throw new IOException(UnavailableMessage);
        try
        {
            var manager = Manager ?? throw new IOException(UnavailableMessage);
            var executor = AndroidApp.Context.MainExecutor ?? throw new IOException(UnavailableMessage);
            using var window = Window(range);
            var recordClass = Java.Lang.Class.FromType(metric switch
            {
                HealthMeasure.Steps => typeof(StepsRecord),
                HealthMeasure.Distance => typeof(DistanceRecord),
                HealthMeasure.ActiveEnergy => typeof(ActiveCaloriesBurnedRecord),
                HealthMeasure.HeartRate => typeof(HeartRateRecord),
                HealthMeasure.Sleep => typeof(SleepSessionRecord),
                HealthMeasure.Weight => typeof(WeightRecord),
                HealthMeasure.BodyFat => typeof(BodyFatRecord),
                HealthMeasure.RestingHeartRate => typeof(RestingHeartRateRecord),
                HealthMeasure.BloodPressure => typeof(BloodPressureRecord),
                HealthMeasure.BloodGlucose => typeof(BloodGlucoseRecord),
                _ => throw new ArgumentOutOfRangeException(nameof(metric))
            });
            // Only inspect metadata. Bound work for dense heart-rate or step streams and report partial results.
            var ids = new HashSet<string>(StringComparer.Ordinal);
            long next = -1;
            for (int page = 0; page < 4; page++)
            {
                token.ThrowIfCancellationRequested();
                using var builder = new ReadRecordsRequestUsingFilters.Builder(recordClass);
                builder.SetTimeRangeFilter(window).SetPageSize(100);
                if (page == 0) builder.SetAscending(false);
                else builder.SetPageToken(next);
                using var request = builder.Build();
                using var response = await ReadPageAsync(manager, request, executor, token).ConfigureAwait(false);
                foreach (JObject item in response.Records)
                {
                    token.ThrowIfCancellationRequested();
                    using var record = item.JavaCast<Android.Health.Connect.DataTypes.Record>()!;
                    using var metadata = record.Metadata;
                    using var origin = metadata.DataOrigin;
                    if (!string.IsNullOrWhiteSpace(origin.PackageName)) ids.Add(origin.PackageName);
                }
                next = response.NextPageToken;
                if (next < 0) break;
            }
            return new(ids.Select(Resolve).ToArray(), next >= 0);
        }
        catch (Exception error) when (error is Java.Lang.Exception or InvalidCastException)
        {
            throw new IOException("Could not look up Health Connect sources.", error);
        }
    }

    [SupportedOSPlatform("android34.0")]
    private async Task<HealthValue?> ReadValueAsync(HealthMeasure metric, HealthDay day, string? package, CancellationToken token)
    {
        var manager = Manager ?? throw new IOException("Health Connect is unavailable.");
        var executor = AndroidApp.Context.MainExecutor ?? throw new IOException("Health Connect is unavailable.");
        using var window = Window(day);
        using var source = package == null ? null : new DataOrigin.Builder().SetPackageName(package).Build();
        return metric switch
        {
            HealthMeasure.RestingHeartRate => await Latest<RestingHeartRateRecord>(r => r.BeatsPerMinute),
            HealthMeasure.BloodPressure => await Latest<BloodPressureRecord>(r => r.Systolic.InMillimetersOfMercury,
                r => r.Diastolic.InMillimetersOfMercury),
            HealthMeasure.BloodGlucose => await Latest<BloodGlucoseRecord>(r => r.Level.InMillimolesPerLiter),
            HealthMeasure.Weight => await Latest<WeightRecord>(r => r.Weight.InGrams),
            HealthMeasure.BodyFat => await Latest<BodyFatRecord>(r => r.Percentage.Value),
            HealthMeasure.Steps => await Aggregate(StepsRecord.StepsCountTotal),
            HealthMeasure.Sleep => await SleepInsights.LatestAsync(this, day, DateTimeOffset.Now, TimeZoneInfo.Local, package, token),
            HealthMeasure.HeartRate => await Aggregate(HeartRateRecord.BpmAvg),
            HealthMeasure.Distance => await Aggregate(DistanceRecord.DistanceTotal),
            HealthMeasure.ActiveEnergy => await Aggregate(ActiveCaloriesBurnedRecord.ActiveCaloriesTotal),
            _ => throw new ArgumentOutOfRangeException(nameof(metric))
        };

        async Task<HealthValue?> Aggregate(AggregationType type)
        {
            // Let Android reconcile overlapping activity records. Never sum providers ourselves.
            using var builder = new AggregateRecordsRequest.Builder(window);
            builder.AddAggregationType(type);
            if (source != null) builder.AddDataOriginsFilter(source);
            using var request = builder.Build();
            using var response = await Receive<AggregateRecordsResponse>(
                callback => manager.Aggregate(request, executor, callback), token);
            using var result = response.Get(type);
            if (result == null) return null;
            var number = metric switch
            {
                HealthMeasure.Distance => result.JavaCast<Length>()!.InMeters,
                HealthMeasure.ActiveEnergy => result.JavaCast<Energy>()!.InCalories,
                _ => result.JavaCast<Java.Lang.Long>()!.LongValue()
            };
            var origins = response.GetDataOrigins(type).Select(o => Resolve(o.PackageName)).ToArray();
            return new(number, origins);
        }

        async Task<HealthValue?> Latest<T>(Func<T, double> value, Func<T, double>? diastolic = null) where T : InstantRecord
        {
            using var builder = new ReadRecordsRequestUsingFilters.Builder(Java.Lang.Class.FromType(typeof(T)));
            builder.SetTimeRangeFilter(window).SetAscending(false).SetPageSize(1);
            if (source != null) builder.AddDataOrigins(source);
            using var request = builder.Build();
            using var response = await ReadPageAsync(manager, request, executor, token);
            if (response.Records.Count == 0) return null;
            using var record = ((JObject)response.Records[0]!).JavaCast<T>()!;
            return new(value(record), [Resolve(record.Metadata.DataOrigin.PackageName)],
                DateTimeOffset.FromUnixTimeMilliseconds(record.Time.ToEpochMilli()), diastolic?.Invoke(record));
        }
    }

    [SupportedOSPlatform("android34.0")]
    private static Task<ReadRecordsResponse> ReadPageAsync(HealthConnectManager manager, ReadRecordsRequest request,
        Java.Util.Concurrent.IExecutor executor, CancellationToken token) =>
        Receive<ReadRecordsResponse>(callback => manager.ReadRecords(request, executor, callback), token);

    [SupportedOSPlatform("android34.0")]
    private static async Task<T> Receive<T>(Action<IOutcomeReceiver> submit, CancellationToken token) where T : JObject
    {
        var receiver = new HealthReceiver();
        submit(receiver);
        // Native callbacks can still arrive after the user navigates away. Don't dispose the peer early.
        var response = await receiver.Completion.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        return response.JavaCast<T>() ?? throw new IOException("Missing Health Connect response.");
    }

    [SupportedOSPlatform("android34.0")]
    private sealed class HealthReceiver : JObject, IOutcomeReceiver
    {
        internal TaskCompletionSource<JObject> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnResult(JObject? result)
        {
            if (result != null) Completion.TrySetResult(result);
            else OnError(null);
        }

        public void OnError(JObject? error) =>
            Completion.TrySetException(new IOException("The Health Connect request failed."));
    }
}
