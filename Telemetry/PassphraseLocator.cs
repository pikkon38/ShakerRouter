using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;

namespace ShakerRouter.Telemetry;

/// <summary>
/// Finds the telemetry passphrase that the game saves in the player's profile
/// (&lt;channel&gt;\USER\Client\*\Profiles\default\attributes.xml, attribute GameTelemetryPassphrase).
/// Looks in the running game's folder first, then in the default install folders.
/// </summary>
public static class PassphraseLocator
{
    private const string Attribute = "GameTelemetryPassphrase";

    private static readonly string[] DefaultRoots =
    {
        @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE",
        @"C:\Program Files\Roberts Space Industries\StarCitizen\PTU",
        @"C:\Program Files\Roberts Space Industries\StarCitizen\EPTU",
    };

    /// <summary>The passphrase, or null when none is saved yet.</summary>
    public static string? Find(string processName)
    {
        try
        {
            foreach (var root in Roots(processName))
            {
                foreach (var file in ProfileFiles(root))
                {
                    string? found = ReadPassphrase(file);
                    if (found != null) return found;
                }
            }
        }
        catch
        {
            // Unreadable folders: no passphrase rather than a crash.
        }
        return null;
    }

    /// <summary>Checks a pasted passphrase the way the game does: printable ASCII, at most 128 characters.</summary>
    public static string? Clean(string? pasted)
    {
        string trimmed = (pasted ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > 128) return null;
        foreach (char c in trimmed)
            if (c < 0x20 || c > 0x7E) return null;
        return trimmed;
    }

    private static IEnumerable<string> Roots(string processName)
    {
        // The running game's channel folder: ...\LIVE\Bin64\StarCitizen.exe -> ...\LIVE
        string? running = RunningRoot(processName);
        if (running != null) yield return running;
        foreach (var root in DefaultRoots)
            if (!string.Equals(root, running, StringComparison.OrdinalIgnoreCase) && Directory.Exists(root))
                yield return root;
    }

    private static string? RunningRoot(string processName)
    {
        Process[] procs;
        try { procs = Process.GetProcessesByName(string.IsNullOrWhiteSpace(processName) ? "StarCitizen" : processName); }
        catch { return null; }

        try
        {
            foreach (var p in procs)
            {
                try
                {
                    string? exe = p.MainModule?.FileName;
                    var bin = exe == null ? null : Path.GetDirectoryName(exe);
                    var root = bin == null ? null : Path.GetDirectoryName(bin);
                    if (root != null && Directory.Exists(root)) return root;
                }
                catch
                {
                    // Access denied (game running elevated): fall back to the default folders.
                }
            }
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
        return null;
    }

    /// <summary>Every client's default profile under the channel folder, newest first.</summary>
    private static IEnumerable<string> ProfileFiles(string root)
    {
        string clients = Path.Combine(root, "USER", "Client");
        if (!Directory.Exists(clients)) return Array.Empty<string>();

        // Windows paths are case-insensitive, so plain Path.Combine finds "profiles\Default" too.
        return Directory.EnumerateDirectories(clients)
            .Select(c => Path.Combine(c, "Profiles", "default", "attributes.xml"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc);
    }

    private static string? ReadPassphrase(string file)
    {
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "Attr" && reader.GetAttribute("name") == Attribute)
                    return Clean(reader.GetAttribute("value"));
            }
        }
        catch
        {
            // Malformed or locked file: treat as missing.
        }
        return null;
    }
}
