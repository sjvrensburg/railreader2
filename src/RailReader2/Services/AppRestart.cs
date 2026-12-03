using System.Diagnostics;
using RailReader2.Services.Updates;

namespace RailReader2.Services;

/// <summary>
/// The command that starts RailReader2 again after this instance exits — the "Restart now" links.
/// It is queued with <see cref="UpdateRelaunch"/> and run by <c>Program.Main</c> after the normal
/// shutdown, so annotations, positions and settings are saved before the new instance reads them
/// (the same path the updater's "Restart Now" uses).
/// </summary>
internal static class AppRestart
{
    /// <summary>The documents to reopen are passed as <c>--open &lt;path&gt;</c> each, in order;
    /// the last one ends up in front.</summary>
    public const string OpenFlag = "--open";

    /// <summary>A command that relaunches this build with <paramref name="documents"/> open, or
    /// null when this process can't tell how it was started.</summary>
    public static ProcessStartInfo? Command(IEnumerable<string> documents)
    {
        ProcessStartInfo psi;
        if (Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage && File.Exists(appImage))
        {
            // The AppImage, not the binary inside its mount, which goes away when this instance exits.
            psi = new ProcessStartInfo(appImage) { UseShellExecute = false };
            // The old runtime's mount variables must not leak into the new instance.
            foreach (var v in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" }) psi.Environment.Remove(v);
        }
        else if (Environment.ProcessPath is { Length: > 0 } exe)
        {
            // The app's own executable (the Inno install, the tarball, an MSIX package — a process it
            // starts keeps the package identity — or a dev build's apphost). Hosted by `dotnet
            // RailReader2.dll`, the dll comes first.
            psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                && Environment.GetCommandLineArgs() is [var dll, ..] && dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                psi.ArgumentList.Add(dll);
        }
        else
        {
            return null;
        }

        foreach (var name in DisplayGpu.VariablesSetByApp) psi.Environment.Remove(name);
        foreach (var doc in documents)
        {
            psi.ArgumentList.Add(OpenFlag);
            psi.ArgumentList.Add(doc);
        }
        return psi;
    }
}
