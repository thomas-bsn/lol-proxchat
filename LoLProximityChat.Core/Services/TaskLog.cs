namespace LoLProximityChat.Core.Services
{
    public static class TaskLog
    {
        // Fire-and-forget without async void: errors are logged instead of lost
        public static void LogErrors(this Task task, string what) =>
            task.ContinueWith(t => Console.WriteLine($"[{what}] {t.Exception!.GetBaseException()}"), TaskContinuationOptions.OnlyOnFaulted);
    }
}
