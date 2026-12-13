using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The time shift tool: shift amount, reference photo, and a real write through ExifTool.</summary>
public sealed class TimeShiftToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Fixed_shift_is_built_from_direction_and_parts()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var vm = new TimeShiftToolViewModel(new AppSettings(), new LogViewModel(), () => _folder.Root);
            Assert.Equal(0, vm.ShiftSeconds);

            vm.Days = 1;
            vm.Hours = 2;
            vm.Minutes = 30;
            Assert.Equal(95400, vm.ShiftSeconds);
            Assert.Equal("+1 d 02:30:00", vm.ShiftText);

            vm.SelectedDirection = TimeShiftToolViewModel.Directions.Single(d => d.Value == -1);
            Assert.Equal(-95400, vm.ShiftSeconds);
            Assert.Equal("−1 d 02:30:00", vm.ShiftText);
            Assert.False(vm.HasUnsavedChanges);
        });
    }

    [Theory]
    [InlineData("2024-07-15 14:30:00", 2024, 7, 15, 14, 30, 0)]
    [InlineData("2024-07-15 14:30", 2024, 7, 15, 14, 30, 0)]
    [InlineData("2024:07:15 14:30:05", 2024, 7, 15, 14, 30, 5)]
    [InlineData("15.7.2024 9:05", 2024, 7, 15, 9, 5, 0)]
    public void Correct_time_accepts_common_formats(string text, int y, int mo, int d, int h, int mi, int s)
    {
        Assert.Equal(new NodaTime.LocalDateTime(y, mo, d, h, mi, s), TimeShiftToolViewModel.ParseInput(text));
    }

    [Fact]
    public void Garbage_is_not_a_time()
    {
        Assert.Null(TimeShiftToolViewModel.ParseInput("yesterday"));
    }

    [Fact]
    public Task Reference_photo_shift_is_written_to_the_raw_sidecar_and_verified()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var raw = _folder.CopySample("tiny.orf", "P1.ORF");
            _folder.CopySample("tiny.orf", "P2.ORF");
            var rawBytes = await File.ReadAllBytesAsync(raw, TestContext.Current.CancellationToken);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, KeepBackups = false });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                vm.SelectedTool = vm.Tools.Single(t => t.Tool == vm.TimeShift);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<TimeShiftView>());
                var tool = vm.TimeShift;

                vm.Browser.SetSelection([vm.Browser.Items.Single(i => i.Name == "P1.ORF")]);
                await tool.UseSelectedAsReferenceCommand.ExecuteAsync(null);
                Assert.True(tool.IsReferenceMode);
                Assert.Equal("2026-07-15 12:00:00", tool.CorrectTimeText);

                // The camera clock was 1 h 15 min behind.
                tool.CorrectTimeText = "2026-07-15 13:15:00";
                Assert.Equal(4500, tool.ShiftSeconds);
                vm.Browser.SetSelection([]);
                await tool.ReadCommand.ExecuteAsync(null);
                Assert.Equal(2, tool.Plan.WriteFiles.Count);
                Assert.Equal("2026-07-15 13:15:00", tool.Rows[0].New);
                Assert.True(tool.HasUnsavedChanges);
                Assert.All(vm.Browser.Items, i => Assert.Equal("⏱", i.ToolMark));
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, "time-shift-tool.png");

                vm.SaveShortcutCommand.Execute(null);
                Assert.True(tool.IsConfirmingApply);
                await tool.ConfirmApplyCommand.ExecuteAsync(null);

                Assert.StartsWith("Verified: all 2", tool.VerificationText, StringComparison.Ordinal);
                Assert.Equal(0, tool.ShiftSeconds);
                Assert.False(tool.HasUnsavedChanges);
                Assert.All(tool.Rows, r => Assert.Equal("2026-07-15 13:15:00", r.Current));
                Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
                Assert.Equal(rawBytes, await File.ReadAllBytesAsync(raw, TestContext.Current.CancellationToken));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
