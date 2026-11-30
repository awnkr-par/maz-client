using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace MazLauncher;

public sealed class BetterBlockEntitiesService
{
    private static readonly HttpClient Http = new();
    private static readonly string DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MazLauncher");
    private const string MarkerName = ".maz-better-block-entities";

    static BetterBlockEntitiesService()
    {
        Http.Timeout = TimeSpan.FromSeconds(15);
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MazLauncher/{CloudUpdateService.CurrentLauncherVersion}");
    }

    public async Task EnsureForMazClientAsync(string mazClientVersion, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(mazClientVersion)) return;

        var modsDir = Path.Combine(DataRoot, "installations", "mazclient", SafeName(mazClientVersion), "mods");
        Directory.CreateDirectory(modsDir);

        // Better Block Entities 1.3.9 for Minecraft 26.2 explicitly targets Sodium
        // 0.9.0-0.9.2. MazClient now requires Sodium 0.9.4-beta.1 for Borderless
        // Fullscreen and the rest of its 26.2 optimization stack, so these cannot
        // coexist. Do not install BBE for this profile, and remove any cached copy
        // from prior launcher versions before Fabric scans the mods directory.
        if (string.Equals(LauncherService.MinecraftVersion, "26.2", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var jar in Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly))
            {
                if (IsBetterBlockEntitiesJar(jar))
                {
                    TryDelete(jar);
                    log?.Invoke("Removed Better Block Entities: its Minecraft 26.2 build is incompatible with the required Sodium 0.9.4-beta.1");
                }
            }

            TryDelete(Path.Combine(modsDir, MarkerName));
            return;
        }

        var markerPath = Path.Combine(modsDir, MarkerName);
        var cachedName = ReadMarker(markerPath);
        var cachedPath = string.IsNullOrWhiteSpace(cachedName) ? string.Empty : Path.Combine(modsDir, cachedName);

        if (!string.IsNullOrWhiteSpace(cachedPath) && File.Exists(cachedPath) && !IsValidFabricModJar(cachedPath))
        {
            log?.Invoke("Discarding invalid cached Better Block Entities JAR");
            TryDelete(cachedPath);
            TryDelete(markerPath);
            cachedName = string.Empty;
            cachedPath = string.Empty;
        }

        try
        {
            var query = $"https://api.modrinth.com/v2/project/better-block-entities/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%22{LauncherService.MinecraftVersion}%22%5D";
            using var response = await Http.GetAsync(query);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);

            JsonElement? stable = null;
            JsonElement? beta = null;
            foreach (var version in doc.RootElement.EnumerateArray())
            {
                if (!version.TryGetProperty("version_type", out var type)) continue;
                var versionType = type.GetString();
                if (stable == null && string.Equals(versionType, "release", StringComparison.OrdinalIgnoreCase))
                {
                    stable = version;
                    break;
                }
                if (beta == null && string.Equals(versionType, "beta", StringComparison.OrdinalIgnoreCase))
                    beta = version;
            }

            var selected = stable ?? beta;
            if (selected == null)
                throw new InvalidOperationException("No compatible Better Block Entities Fabric release or beta is available for Minecraft 26.2.");

            if (stable == null)
                log?.Invoke("No stable Better Block Entities build is published for Minecraft 26.2; using the newest compatible Fabric beta");

            var files = selected.Value.GetProperty("files");
            if (files.GetArrayLength() == 0)
                throw new InvalidDataException("Better Block Entities release contains no files.");

            var selectedFile = files[0];
            foreach (var file in files.EnumerateArray())
            {
                if (file.TryGetProperty("primary", out var primary) && primary.GetBoolean())
                {
                    selectedFile = file;
                    break;
                }
            }

            var fileName = selectedFile.GetProperty("filename").GetString() ?? throw new InvalidDataException("Better Block Entities filename missing.");
            var url = selectedFile.GetProperty("url").GetString() ?? throw new InvalidDataException("Better Block Entities URL missing.");
            var target = Path.Combine(modsDir, fileName);

            if (File.Exists(target) && !IsValidFabricModJar(target))
            {
                log?.Invoke("Repairing invalid Better Block Entities cache entry");
                TryDelete(target);
            }

            if (!File.Exists(target))
            {
                log?.Invoke("Downloading managed optimization: Better Block Entities");
                var temp = target + "." + Guid.NewGuid().ToString("N") + ".download";
                try
                {
                    using var download = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                    download.EnsureSuccessStatusCode();
                    await using var source = await download.Content.ReadAsStreamAsync();
                    await using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        await source.CopyToAsync(destination);
                        await destination.FlushAsync();
                    }

                    if (!IsValidFabricModJar(temp))
                        throw new InvalidDataException("Downloaded Better Block Entities file is not a valid Fabric mod JAR.");

                    File.Move(temp, target, true);
                }
                finally
                {
                    TryDelete(temp);
                }
            }

            if (!IsValidFabricModJar(target))
                throw new InvalidDataException("Better Block Entities cache validation failed.");

            if (!string.IsNullOrWhiteSpace(cachedName)
                && !string.Equals(cachedName, fileName, StringComparison.OrdinalIgnoreCase)
                && File.Exists(cachedPath))
            {
                TryDelete(cachedPath);
            }

            File.WriteAllText(markerPath, fileName);
            log?.Invoke("Better Block Entities Fabric JAR verified and cached");
        }
        catch when (!string.IsNullOrWhiteSpace(cachedName)
                    && File.Exists(cachedPath)
                    && IsValidFabricModJar(cachedPath))
        {
            log?.Invoke("Using validated cached Better Block Entities while offline");
        }
    }

    private static bool IsBetterBlockEntitiesJar(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var metadata = archive.Entries.FirstOrDefault(entry =>
                string.Equals(entry.FullName.Replace('\\\\', '/'), "fabric.mod.json", StringComparison.OrdinalIgnoreCase));
            if (metadata == null || metadata.Length == 0) return false;
            using var stream = metadata.Open();
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.TryGetProperty("id", out var id)
                   && string.Equals(id.GetString(), "betterblockentities", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsValidFabricModJar(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var metadata = archive.Entries.FirstOrDefault(entry =>
                string.Equals(entry.FullName.Replace('\\', '/'), "fabric.mod.json", StringComparison.OrdinalIgnoreCase));
            if (metadata == null || metadata.Length == 0) return false;

            using var metadataStream = metadata.Open();
            using var doc = JsonDocument.Parse(metadataStream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (!doc.RootElement.TryGetProperty("id", out var id)) return false;
            return id.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(id.GetString());
        }
        catch
        {
            return false;
        }
    }

    private static string ReadMarker(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty; }
        catch { return string.Empty; }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Cache cleanup is best-effort; a locked file will be retried next launch.
        }
    }

    private static string SafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
    }
}
