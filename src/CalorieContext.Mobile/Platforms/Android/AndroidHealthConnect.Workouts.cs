using Android.Content.PM;
using Android.Health.Connect;
using Android.Health.Connect.DataTypes;
using Android.Runtime;
using AndroidApp = Android.App.Application;
using JObject = Java.Lang.Object;

namespace CalorieContext.Mobile;

internal sealed partial class AndroidHealthConnect
{
    private const string ReadExercise = "android.permission.health.READ_EXERCISE";
    public bool CanReadWorkouts => OperatingSystem.IsAndroidVersionAtLeast(34)
        && AndroidApp.Context.CheckSelfPermission(ReadExercise) == Permission.Granted;

    private sealed class WorkoutPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions => [(ReadExercise, true)];
    }

    public async Task RequestWorkoutsAsync()
    {
        try { await new WorkoutPermission().RequestAsync(); }
        catch (Java.Lang.Exception error) { throw new IOException("Could not request workout access.", error); }
    }

    public async Task<WorkoutBatch> ReadWorkoutsAsync(HealthDay day, CancellationToken token)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34) || !CanReadWorkouts) throw new IOException(UnavailableMessage);
        try
        {
            var manager = Manager ?? throw new IOException(UnavailableMessage);
            var executor = AndroidApp.Context.MainExecutor ?? throw new IOException(UnavailableMessage);
            using var window = Window(day);
            using var type = Java.Lang.Class.FromType(typeof(ExerciseSessionRecord));
            var sessions = new List<ConnectedWorkout>();
            long next = -1;
            for (int page = 0; page < 4; page++)
            {
                token.ThrowIfCancellationRequested();
                using var builder = new ReadRecordsRequestUsingFilters.Builder(type);
                builder.SetTimeRangeFilter(window).SetPageSize(100);
                if (page == 0) builder.SetAscending(false);
                else builder.SetPageToken(next);
                using var request = builder.Build();
                using var response = await ReadPageAsync(manager, request, executor, token).ConfigureAwait(false);
                foreach (JObject item in response.Records)
                {
                    token.ThrowIfCancellationRequested();
                    using var session = item.JavaCast<ExerciseSessionRecord>()!;
                    using var metadata = session.Metadata;
                    using var origin = metadata.DataOrigin;
                    using var start = session.StartTime;
                    using var end = session.EndTime;
                    if (string.IsNullOrWhiteSpace(origin.PackageName) || string.IsNullOrWhiteSpace(metadata.Id)) continue;
                    // Ignore titles, notes, segments and routes. Save only an activity type and elapsed duration.
                    string name = (ExerciseSessionTypeEnum)session.ExerciseType switch
                    {
                        ExerciseSessionTypeEnum.Running => "Running",
                        ExerciseSessionTypeEnum.RunningTreadmill => "Treadmill run",
                        ExerciseSessionTypeEnum.Walking => "Walking",
                        ExerciseSessionTypeEnum.Hiking => "Hiking",
                        ExerciseSessionTypeEnum.Biking => "Cycling",
                        ExerciseSessionTypeEnum.BikingStationary => "Stationary cycling",
                        ExerciseSessionTypeEnum.IceHockey => "Ice hockey",
                        ExerciseSessionTypeEnum.StrengthTraining => "Strength training",
                        ExerciseSessionTypeEnum.SwimmingPool => "Pool swimming",
                        ExerciseSessionTypeEnum.SwimmingOpenWater => "Open water swimming",
                        ExerciseSessionTypeEnum.Yoga => "Yoga",
                        // Keep the Health Connect sport for matching a typed or estimated
                        // check-in. Never guess an intensity or MET from the session type.
                        ExerciseSessionTypeEnum.Badminton => "Badminton",
                        ExerciseSessionTypeEnum.Baseball => "Baseball",
                        ExerciseSessionTypeEnum.Basketball => "Basketball",
                        ExerciseSessionTypeEnum.BootCamp => "Boot camp",
                        ExerciseSessionTypeEnum.Boxing => "Boxing",
                        ExerciseSessionTypeEnum.Calisthenics => "Calisthenics",
                        ExerciseSessionTypeEnum.Cricket => "Cricket",
                        ExerciseSessionTypeEnum.Dancing => "Dancing",
                        ExerciseSessionTypeEnum.Elliptical => "Elliptical",
                        ExerciseSessionTypeEnum.ExerciseClass => "Exercise class",
                        ExerciseSessionTypeEnum.Fencing => "Fencing",
                        ExerciseSessionTypeEnum.FootballAmerican => "American football",
                        ExerciseSessionTypeEnum.FootballAustralian => "Australian football",
                        ExerciseSessionTypeEnum.FrisbeeDisc => "Frisbee",
                        ExerciseSessionTypeEnum.Golf => "Golf",
                        ExerciseSessionTypeEnum.Gymnastics => "Gymnastics",
                        ExerciseSessionTypeEnum.Handball => "Handball",
                        ExerciseSessionTypeEnum.HighIntensityIntervalTraining => "HIIT",
                        ExerciseSessionTypeEnum.IceSkating => "Ice skating",
                        ExerciseSessionTypeEnum.MartialArts => "Martial arts",
                        ExerciseSessionTypeEnum.Paddling => "Paddling",
                        ExerciseSessionTypeEnum.Paragliding => "Paragliding",
                        ExerciseSessionTypeEnum.Pilates => "Pilates",
                        ExerciseSessionTypeEnum.Racquetball => "Racquetball",
                        ExerciseSessionTypeEnum.RockClimbing => "Rock climbing",
                        ExerciseSessionTypeEnum.RollerHockey => "Roller hockey",
                        ExerciseSessionTypeEnum.Rowing => "Rowing",
                        ExerciseSessionTypeEnum.RowingMachine => "Rowing machine",
                        ExerciseSessionTypeEnum.Rugby => "Rugby",
                        ExerciseSessionTypeEnum.Sailing => "Sailing",
                        ExerciseSessionTypeEnum.ScubaDiving => "Scuba diving",
                        ExerciseSessionTypeEnum.Skating => "Skating",
                        ExerciseSessionTypeEnum.Skiing => "Skiing",
                        ExerciseSessionTypeEnum.Snowboarding => "Snowboarding",
                        ExerciseSessionTypeEnum.Snowshoeing => "Snowshoeing",
                        ExerciseSessionTypeEnum.Soccer => "Soccer",
                        ExerciseSessionTypeEnum.Softball => "Softball",
                        ExerciseSessionTypeEnum.Squash => "Squash",
                        ExerciseSessionTypeEnum.StairClimbing => "Stair climbing",
                        ExerciseSessionTypeEnum.StairClimbingMachine => "Stair machine",
                        ExerciseSessionTypeEnum.Stretching => "Stretching",
                        ExerciseSessionTypeEnum.Surfing => "Surfing",
                        ExerciseSessionTypeEnum.TableTennis => "Table tennis",
                        ExerciseSessionTypeEnum.Tennis => "Tennis",
                        ExerciseSessionTypeEnum.Volleyball => "Volleyball",
                        ExerciseSessionTypeEnum.WaterPolo => "Water polo",
                        ExerciseSessionTypeEnum.Weightlifting => "Weightlifting",
                        ExerciseSessionTypeEnum.Wheelchair => "Wheelchair",
                        _ => "Workout"
                    };
                    sessions.Add(new(metadata.Id, Resolve(origin.PackageName), name,
                        DateTimeOffset.FromUnixTimeMilliseconds(start.ToEpochMilli()),
                        DateTimeOffset.FromUnixTimeMilliseconds(end.ToEpochMilli())));
                }
                next = response.NextPageToken;
                if (next < 0) break;
            }
            return new(sessions.ToArray(), next >= 0);
        }
        catch (Exception error) when (error is Java.Lang.Exception or InvalidCastException)
        {
            throw new IOException("Could not read workout sessions.", error);
        }
    }
}
