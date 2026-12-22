using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Whether MultiACE is ejecting spools, wherever the eject was started (here, on the printer, after a print). A new
/// spool put in during one makes the ACE read its tag while it unloads another slot, which can freeze the ACE until its
/// power is switched off and on. Goes by MultiACE's console lines and by ForgeControl's own queue.
/// </summary>
public sealed class EjectWatch
{
    public const string Note = "Ejecting spools. Don't put new ones in until it's done: it can freeze the ACE.";

    /// <summary>Between two slots of an Eject all there is a "done", then the next one starts at once.</summary>
    static readonly TimeSpan Between = TimeSpan.FromSeconds(8);
    /// <summary>One slot takes up to about three minutes; an eject that failed never says it is done.</summary>
    static readonly TimeSpan Longest = TimeSpan.FromMinutes(6);

    DateTime _until = DateTime.MinValue;
    bool _queued;

    /// <summary>A line from the printer's console. True when it was about an eject.</summary>
    public bool Line(string line, DateTime now)
    {
        // Only the message itself ("msg.eject_start"), not text that mentions one.
        var m = Regex.Match(line.Trim(), @"^(?://\s*)?msg\.eject_(unload_head|start|done|all_done)$");
        if (!m.Success) return false;
        _until = m.Groups[1].Value switch { "all_done" => DateTime.MinValue, "done" => now + Between, _ => now + Longest };
        return true;
    }

    /// <summary>ForgeControl's own eject runs, or not. When it ends, so does the eject.</summary>
    public void Queue(bool running)
    {
        if (_queued && !running) _until = DateTime.MinValue;
        _queued = running;
    }

    public bool Running(DateTime now) => _queued || now < _until;
}
