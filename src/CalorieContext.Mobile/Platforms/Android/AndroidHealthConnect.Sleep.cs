using Android.Health.Connect;
using Android.Health.Connect.DataTypes;
using Android.Runtime;
using AndroidApp = Android.App.Application;
using JObject = Java.Lang.Object;

namespace CalorieContext.Mobile;

internal sealed partial class AndroidHealthConnect
{
    public async Task<SleepBatch> ReadNightsAsync(HealthDay window, string? sourceId, CancellationToken token)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34) || !Allowed(HealthMeasureInfo.Sleep))
            throw new IOException(UnavailableMessage);
        try
        {
            var manager = Manager ?? throw new IOException(UnavailableMessage);
            var executor = AndroidApp.Context.MainExecutor ?? throw new IOException(UnavailableMessage);
            using var range = Window(window);
            using var source = sourceId == null ? null : new DataOrigin.Builder().SetPackageName(sourceId).Build();
            using var type = Java.Lang.Class.FromType(typeof(SleepSessionRecord));
            var sessions = new List<SleepSession>();
            long next = -1;
            for (int page = 0; page < 4; page++)
            {
                token.ThrowIfCancellationRequested();
                using var builder = new ReadRecordsRequestUsingFilters.Builder(type);
                builder.SetTimeRangeFilter(range).SetPageSize(100);
                if (source != null) builder.AddDataOrigins(source);
                if (page == 0) builder.SetAscending(false);
                else builder.SetPageToken(next);
                using var request = builder.Build();
                using var response = await ReadPageAsync(manager, request, executor, token).ConfigureAwait(false);
                foreach (JObject item in response.Records)
                {
                    token.ThrowIfCancellationRequested();
                    using var record = item.JavaCast<SleepSessionRecord>()!;
                    using var metadata = record.Metadata;
                    using var origin = metadata.DataOrigin;
                    if (string.IsNullOrWhiteSpace(origin.PackageName) || sourceId != null && sourceId != origin.PackageName) continue;
                    var start = DateTimeOffset.FromUnixTimeMilliseconds(record.StartTime.ToEpochMilli());
                    var end = DateTimeOffset.FromUnixTimeMilliseconds(record.EndTime.ToEpochMilli());
                    var awake = new List<HealthDay>();
                    foreach (var stage in record.Stages)
                    {
                        using (stage)
                        {
                            if ((SleepStageType)stage.Type is not (SleepStageType.Awake or SleepStageType.AwakeInBed or SleepStageType.AwakeOutOfBed))
                                continue;
                            awake.Add(new(DateTimeOffset.FromUnixTimeMilliseconds(stage.StartTime.ToEpochMilli()),
                                DateTimeOffset.FromUnixTimeMilliseconds(stage.EndTime.ToEpochMilli())));
                        }
                    }
                    sessions.Add(new(Resolve(origin.PackageName), start, end, SleepSession.AwakeTime(start, end, awake)));
                }
                next = response.NextPageToken;
                if (next < 0) break;
            }
            return new(sessions.ToArray(), next >= 0);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidCastException)
        {
            throw new IOException("Sleep sessions could not be read.", ex);
        }
    }
}
