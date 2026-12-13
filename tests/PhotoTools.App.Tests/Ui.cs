using Avalonia.Headless;

namespace PhotoTools.App.Tests;

/// <summary>
/// Runs test code on the Avalonia headless UI thread. Avalonia.Headless.XUnit does not support xunit.v3 4.x yet,
/// so the session is driven directly: one session per test assembly, as [AvaloniaFact] would do.
/// </summary>
internal static class Ui
{
    private static HeadlessUnitTestSession Session => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(Ui).Assembly);

    public static Task RunAsync(Func<Task> body)
    {
        return Session.Dispatch(
            async () =>
            {
                await body();
                return true;
            },
            TestContext.Current.CancellationToken);
    }

    public static Task RunAsync(Action body)
    {
        return Session.Dispatch(body, TestContext.Current.CancellationToken);
    }
}
