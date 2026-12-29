using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// Finds the printed tests that still wait for a result, wherever they were started: a test printed while the app was
/// closed (the printer's history knows), and one started on another paired PC (the server passes them on).
/// </summary>
public static class WaitingTests
{
    /// <summary>The newest printed test with no result yet, for this printer and toolhead when given (a week back).</summary>
    public static CalibrationJob? Waiting(IEnumerable<CalibrationJob> jobs, string? printer = null, int? head = null, string? preset = null) =>
        jobs.Where(j => j.Printed != null && j.Saved == null && j.Made > DateTime.Now.AddDays(-7)
                        && (printer == null || j.Printer == printer) && (head == null || j.Head == head) && (preset == null || j.Filament == preset))
            .MaxBy(j => j.Made);

    static bool _noShare;   // the server can't share tests (older), or didn't answer: said once
    static Task? _looking;

    /// <summary>Asks the server (on a paired PC) and the printers' histories. Never throws.</summary>
    public static Task LookAsync(IReadOnlyList<PrinterViewModel> printers) =>
        _looking is { IsCompleted: false } busy ? busy : _looking = LookNowAsync(printers);

    static async Task LookNowAsync(IReadOnlyList<PrinterViewModel> printers)
    {
        await ShareAsync();
        var unprinted = Calibration.Jobs().Where(j => j.Printed == null && j.Saved == null && j.Gcode.Length > 0).ToList();
        foreach (var group in unprinted.GroupBy(j => j.Printer))
        {
            if (printers.FirstOrDefault(x => x.Name == group.Key) is not { IsOnline: true } p) continue;
            try
            {
                // Finished, or printing now. It must have started after the test was made, because a test made again has
                // the same file name as the one before it.
                var printed = (await PrinterFiles.HistoryAsync(p.Moonraker, 50)).Where(h => h.Status is "completed" or "in_progress");
                Calibration.MarkPrinted(group, printed.Select(h => (h.File, h.Started)));
            }
            catch (Exception e) { Log.Warn($"Calibration: couldn't read {p.Name}'s history for a printed test", e); }
        }
    }

    /// <summary>On a paired PC: gives the server this PC's printed tests and takes the ones it has.</summary>
    public static async Task ShareAsync()
    {
        if (!App.Settings.IsClient) return;
        try
        {
            Calibration.Merge(await HubClient.ShareTestsAsync(Calibration.Shared()));
            _noShare = false;
        }
        catch (Exception e)
        {
            if (!_noShare) Log.Info("Calibration: the test prints weren't shared with the server: " + PlainError.Text(e));
            _noShare = true;
        }
    }
}
