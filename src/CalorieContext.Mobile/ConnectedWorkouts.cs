using System.Security.Cryptography;
using System.Text;

namespace CalorieContext.Mobile;

internal sealed record ConnectedWorkout(string Id, HealthSource Source, string Name, DateTimeOffset Start, DateTimeOffset End)
{
    internal string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Source.Id + "\n" + Id)));
    internal double Minutes => Math.Round((End - Start).TotalMinutes, 2);

    // A session belongs to the day it started, even if it crosses midnight.
    internal bool Eligible(HealthDay window, DateTimeOffset now, string? sourceId) =>
        !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Source.Id)
        && (sourceId == null || sourceId == Source.Id)
        && !string.IsNullOrWhiteSpace(Name) && Name.Length <= ActivityCheckIn.MaxNameLength
        && Start >= window.Start && Start < window.End && End <= now && End > Start
        && (End - Start).TotalMinutes <= ActivityCheckIn.MaxMinutes && ActivityCheckIn.IsValidDuration(Minutes);
}

internal sealed record WorkoutBatch(ConnectedWorkout[] Items, bool Incomplete)
{
    internal ConnectedWorkout[] Completed(HealthDay window, DateTimeOffset now, string? sourceId) =>
        Items.Where(w => w.Eligible(window, now, sourceId)).DistinctBy(w => w.Key).OrderByDescending(w => w.Start).ToArray();
}
