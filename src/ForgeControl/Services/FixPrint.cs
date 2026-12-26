using System.IO;
using System.Text;

namespace ForgeControl.Services;

/// <summary>From the phone: the journal's print, photos of it (data URLs) and what's wrong in your own words.</summary>
public sealed record PhoneFixRequest(string Id, List<string>? Photos, string? Text);

/// <summary>
/// Fix my print: the question Claude gets about a print that didn't come out right. It carries the settings the print
/// really used, what's calibrated, and what your good prints of that filament had, so the answer isn't a general list of
/// tips. Claude suggests one change; nothing changes until you say so.
/// </summary>
public static class FixPrint
{
    public static string Prompt(JournalEntry e, string? words, JournalLesson? lesson, IReadOnlyList<string> calibration, string? photoPath, bool photoAttached)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Fix my print. This print didn't come out the way I want.");
        sb.AppendLine(words is { Length: > 0 } ? $"What I see: {words.Trim()}" : "I haven't said what's wrong: look at the photo and say what you see first.");
        if (photoAttached) sb.AppendLine("My photo of it is attached.");
        else if (photoPath != null) sb.AppendLine($"The photo of it is at {photoPath}. Look at it first.");
        else sb.AppendLine("There's no photo, so say how sure you are.");
        sb.AppendLine().AppendLine("What it really printed with (from its sliced file and the printer's history):").AppendLine(PrintJournal.Describe(e));
        if (calibration.Count > 0) sb.AppendLine().AppendLine("Calibration of its filaments:").AppendLine(string.Join("\n", calibration));
        if (lesson != null)
            sb.AppendLine().AppendLine($"My good prints with {lesson.Filament} ({lesson.Good} good, {lesson.Bad} bad) had:").AppendLine(string.Join("\n", lesson.Lines));
        sb.AppendLine().AppendLine("""
            How to answer:
            1. Say in one or two sentences what is wrong in the photo and where. If the photo can't show it, say so.
            2. Say the most likely cause, using the numbers above. A calibration that isn't done yet, damp filament or a dirty plate can be the answer too.
            3. Suggest ONE change: the setting's name, its value now and the value to try, and which preset it is in. One change at a time, so we can tell what helped.
            4. Say what to look for on the next print, and what it costs (time, strength) if anything.
            The settings above are read from the sliced file, so don't look them up again: look at the photo, read a preset only if you need a value that isn't here, and answer.
            Keep it short and plain. Don't change anything, and don't print anything: ask me first. If I say yes, make that one change in the preset it's already in, never in a copy.
            """);
        return sb.ToString();
    }

    /// <summary>What's calibrated and what isn't, a line per filament preset the print used.</summary>
    public static List<string> Calibration(JournalEntry e)
    {
        var lines = new List<string>();
        List<string> names;
        try { names = ProjectConverter.Filaments(); } catch { return lines; }
        foreach (var f in e.Filaments.Select(f => f.Preset).Distinct())
            try
            {
                if (names.FirstOrDefault(n => SlicerProfiles.Pretty(n) == f) is not { } preset) continue;
                var done = CalibrationStatus.Done(preset, SlicerProfiles.Flatten("filament", preset));
                string List(IEnumerable<WizardStep> steps) => string.Join(", ", steps.Select(s => CalibrationWizard.Title(s).ToLowerInvariant())) is { Length: > 0 } t ? t : "none";
                lines.Add($"{f}: done: {List(CalibrationWizard.Steps.Where(done.Contains))}. Not done: {List(CalibrationWizard.Steps.Where(s => !done.Contains(s)))}.");
            }
            catch (Exception x) { Log.Warn($"Fix my print: couldn't read the calibration of {f}", x); }
        return lines;
    }

    static JournalLesson? Lesson(JournalEntry e, IEnumerable<JournalEntry> all) =>
        e.Filaments.MaxBy(f => f.Grams) is { Preset.Length: > 0 } f ? PrintJournal.Learn(all, f.Preset) : null;

    /// <summary>From the phone: into the phone's Claude chat. Null when it went, else why not.</summary>
    public static string? FromPhone(PhoneFixRequest r, PrintJournal journal, string? who)
    {
        if (journal.Find(r.Id) is not { } e) return "That print isn't in the journal any more.";
        var words = r.Text?.Trim() is { Length: > 1000 } l ? l[..1000] : r.Text?.Trim();
        var photos = r.Photos ?? new();
        // No photo from the phone: the camera's picture of the finished print, when there is one.
        if (photos.Count == 0 && PrintJournal.Picture(e, false) is { } own) photos = ["data:image/jpeg;base64," + Convert.ToBase64String(own)];
        var prompt = Prompt(e, words, Lesson(e, journal.All), Calibration(e), null, photos.Count > 0);
        return PhoneChat.Send(new PhoneChatSend($"Fix my print: {e.Title}" + (words is { Length: > 0 } ? $"\n{words}" : ""), photos), who, prompt);
    }

    /// <summary>On a PC: the question for the Claude panel, with the photo put where Claude can read it.</summary>
    public static string ForPanel(JournalEntry e, IEnumerable<JournalEntry> all, string? photo, string? words)
    {
        string? seen = null;
        if (photo != null)
        {
            var folder = Path.Combine(ClaudeWorkspace.Folder, "photos");
            Directory.CreateDirectory(folder);
            seen = Photos.Keep(photo, folder);
        }
        return Prompt(e, words, Lesson(e, all), Calibration(e), seen, false);
    }
}
