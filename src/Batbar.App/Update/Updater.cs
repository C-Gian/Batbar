using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Batbar.Core.Diagnostics;

namespace Batbar.App.Update;

/// <summary>A newer batbar found on GitHub Releases.</summary>
internal sealed record UpdateInfo(Version Version, string Notes, string AssetName, string AssetUrl, long AssetSize, string? Sha256);

/// <summary>
/// In-app updates from GitHub Releases (public repo: no account, no cost).
/// Installed copy: downloads the new setup to %TEMP% and runs it silently; the setup closes us,
/// replaces batbar.exe and starts the new version ("/relaunch=1").
/// Portable copy: swaps the exe next to itself (a running exe can be renamed on Windows) and restarts.
/// </summary>
internal static class Updater
{
    private const string ReleasesApi = "https://api.github.com/repos/C-Gian/Batbar/releases?per_page=20";

    /// <summary>Separates the changelog from the install instructions in a release's notes.</summary>
    private const string NotesSeparator = "\n---";

    private static readonly HttpClient Http = CreateClient();

    private static string TempFolder => Path.Combine(Path.GetTempPath(), "batbar-update");

    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "batbar.exe");

    /// <summary>Version of this exe (Major.Minor.Build). 0.0.0 = development build: updates disabled.</summary>
    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static bool IsDevelopmentBuild => Current == new Version(0, 0, 0);

    /// <summary>Installed with the setup (Inno Setup leaves its uninstaller next to the exe) or portable.</summary>
    public static bool IsInstalled => File.Exists(Path.Combine(Path.GetDirectoryName(ExePath) ?? "", "unins000.exe"));

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("batbar-updater", "1.0"));
        return client;
    }

    /// <summary>Newest release above <see cref="Current"/>, or null if up to date. Throws on network errors.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        if (IsDevelopmentBuild) return null;

        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);

        var newer = new List<(Version Version, JsonElement Release)>();
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) continue;
            version = new Version(version.Major, version.Minor, Math.Max(0, version.Build));
            if (version > Current) newer.Add((version, release));
        }
        if (newer.Count == 0) return null;
        newer.Sort((a, b) => b.Version.CompareTo(a.Version));

        // The newest release that has the file this copy needs (setup or portable exe).
        foreach (var (version, release) in newer)
        {
            var wanted = IsInstalled ? $"batbar-setup-{version}.exe" : $"batbar-{version}-portable.exe";
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (!string.Equals(asset.GetProperty("name").GetString(), wanted, StringComparison.OrdinalIgnoreCase)) continue;

                var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                var sha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;

                // Changelog of every version the user is skipping, newest first.
                var notes = new StringBuilder();
                foreach (var (v, r) in newer.Where(n => n.Version <= version))
                {
                    if (notes.Length > 0) notes.AppendLine();
                    notes.AppendLine($"batbar {v}");
                    notes.AppendLine(ToPlainText(r.TryGetProperty("body", out var body) ? body.GetString() : null));
                }

                return new UpdateInfo(version, notes.ToString().TrimEnd(), wanted,
                    asset.GetProperty("browser_download_url").GetString() ?? "",
                    asset.GetProperty("size").GetInt64(), sha256);
            }
        }
        return null;
    }

    /// <summary>Downloads the update to a temp folder and checks it. Returns the file path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(TempFolder);
        var path = Path.Combine(TempFolder, info.AssetName);

        using (var response = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? info.AssetSize;
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                done += read;
                if (total > 0) progress.Report((double)done / total);
            }
        }

        var size = new FileInfo(path).Length;
        if (info.AssetSize > 0 && size != info.AssetSize)
            throw new IOException($"Downloaded {size} bytes, expected {info.AssetSize}");

        if (info.Sha256 is not null)
        {
            await using var file = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false));
            if (!hash.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The downloaded file is damaged (checksum mismatch)");
        }

        Log.Info($"Update: downloaded {info.AssetName} ({size} bytes)");
        return path;
    }

    /// <summary>
    /// Starts installing the downloaded update. On success the caller must exit right away:
    /// the setup (or the new portable exe) starts the new version.
    /// </summary>
    public static void Apply(string downloaded)
    {
        if (IsInstalled)
        {
            Log.Info("Update: running the setup silently");
            Process.Start(new ProcessStartInfo(downloaded, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /relaunch=1")
            {
                UseShellExecute = false,
                WorkingDirectory = TempFolder,
            });
            return;
        }

        // Portable: rename the running exe, put the new one in its place, start it.
        var exe = ExePath;
        var old = exe + ".old";
        File.Delete(old);
        File.Move(exe, old);
        try
        {
            File.Copy(downloaded, exe);
        }
        catch
        {
            File.Move(old, exe); // put things back as they were
            throw;
        }
        TryDelete(downloaded);
        Log.Info("Update: portable exe replaced, restarting");
        Process.Start(new ProcessStartInfo(exe, "--after-update") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
    }

    /// <summary>Removes leftovers of a previous update (old portable exe, downloaded setup).</summary>
    public static void CleanUp()
    {
        TryDelete(ExePath + ".old");
        try
        {
            if (Directory.Exists(TempFolder)) Directory.Delete(TempFolder, recursive: true);
        }
        catch
        {
            // The setup may still be finishing: try again next time.
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* still in use: next start */ }
    }

    /// <summary>Release notes (Markdown) → plain text for the dialog; drops the install instructions.</summary>
    internal static string ToPlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var text = markdown.Replace("\r\n", "\n");
        var cut = text.IndexOf(NotesSeparator, StringComparison.Ordinal);
        if (cut >= 0) text = text[..cut];

        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd().Replace("**", "").Replace("`", "");
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('#')) line = trimmed.TrimStart('#').Trim();
            else if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) line = "•  " + trimmed[2..];
            lines.Add(line);
        }
        return string.Join(Environment.NewLine, lines).Trim();
    }
}
