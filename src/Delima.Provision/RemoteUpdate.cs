using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Delima.Core.Store;
using Delima.Win32.Store;

namespace Delima.Provision;

/// <summary>
/// Lab-PC side of remote roster updates. After a PC is provisioned from a bundle that carries an
/// update link, a SYSTEM scheduled task runs "Delima.Provision.exe --update" hourly and at start-up.
/// It downloads the bundle, and if it changed, re-provisions with the saved admin passphrase.
/// </summary>
[SuppressMessage("Interoperability", "CA1416:Validate platform compatibility")]
public static class RemoteUpdate
{
    public const string TaskName = "DELIMa Kemas Kini Senarai Murid";
    public const string StartupTaskName = TaskName + " (Mula)";
    private const string ConfigFileName = "remote-update.dat";
    private const string HashFileName = "remote-update.sha256";
    private const string LogFileName = "remote-update.log";
    private const long MaxBundleBytes = 50L * 1024 * 1024;
    private static readonly byte[] Entropy = "DELIMa.RemoteUpdate.v1"u8.ToArray();

    private sealed record Saved(string Url, string Passphrase, string PupilAccount, string? PreferredBrowser);

    /// <summary>
    /// Saves the link + passphrase (DPAPI LocalMachine, readable by SYSTEM/Administrators only) and registers the tasks.
    /// </summary>
    public static void Enable(ProvisionOptions options, string storeDir, string url, ReadOnlySpan<char> passphrase, byte[] appliedBundle, TextWriter log)
    {
        var saved = new Saved(url.Trim(), new string(passphrase), options.PupilAccount, options.PreferredBrowser);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(saved);
        try
        {
            string configPath = Path.Combine(storeDir, ConfigFileName);
            File.WriteAllBytes(configPath, ProtectedData.Protect(json, Entropy, DataProtectionScope.LocalMachine));
            RestrictToAdmins(configPath);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }

        File.WriteAllText(Path.Combine(storeDir, HashFileName), Sha256(appliedBundle));

        string exe = InstallSelf(options, log);
        string run = $"\"{exe}\" --update" + (options.TargetDirectory != null ? $" --target-dir \"{options.TargetDirectory}\"" : "");
        Schtasks(log, "/Create", "/TN", TaskName, "/TR", run, "/SC", "HOURLY", "/RU", "SYSTEM", "/RL", "HIGHEST", "/F");
        Schtasks(log, "/Create", "/TN", StartupTaskName, "/TR", run, "/SC", "ONSTART", "/DELAY", "0001:00", "/RU", "SYSTEM", "/RL", "HIGHEST", "/F");
        log.WriteLine($"[BERJAYA] Kemas kini jauh aktif. PC ini akan menyemak pautan setiap jam: {url}");
    }

    /// <summary>
    /// Turns remote update off (bundle no longer carries a link). Safe to call when it was never on.
    /// </summary>
    public static void Disable(string storeDir, TextWriter log)
    {
        string configPath = Path.Combine(storeDir, ConfigFileName);
        if (!File.Exists(configPath)) return;
        File.Delete(configPath);
        File.Delete(Path.Combine(storeDir, HashFileName));
        Schtasks(log, "/Delete", "/TN", TaskName, "/F");
        Schtasks(log, "/Delete", "/TN", StartupTaskName, "/F");
        log.WriteLine("[MAKLUMAT] Kemas kini jauh dimatikan untuk PC ini.");
    }

    /// <summary>
    /// Entry point for the scheduled task. Never touches the current store unless the new bundle decrypts and validates.
    /// </summary>
    public static int Run(string? targetDirectory)
    {
        string storeDir = targetDirectory ?? DpapiCredentialStore.GetDefaultStoreDirectory();
        using var log = OpenLog(storeDir);
        log.WriteLine($"--- {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} semakan kemas kini ---");

        Saved? saved = Load(storeDir);
        if (saved == null)
        {
            log.WriteLine("[MAKLUMAT] Kemas kini jauh tidak dikonfigurasi.");
            return ProvisionEngine.ExitInvalidArgsOrNotFound;
        }

        byte[] bundle;
        try
        {
            bundle = Download(saved.Url);
        }
        catch (Exception ex)
        {
            // Offline or link broken: keep using the current roster.
            log.WriteLine($"[AMARAN] Gagal memuat turun: {ex.Message}");
            return ProvisionEngine.ExitInvalidArgsOrNotFound;
        }

        string hashPath = Path.Combine(storeDir, HashFileName);
        if (File.Exists(hashPath) && File.ReadAllText(hashPath).Trim() == Sha256(bundle))
        {
            log.WriteLine("[MAKLUMAT] Tiada perubahan.");
            return ProvisionEngine.ExitSuccess;
        }

        string tmp = Path.Combine(storeDir, "remote-update.dlmpack.tmp");
        try
        {
            File.WriteAllBytes(tmp, bundle);
            var result = ProvisionEngine.Execute(new ProvisionOptions
            {
                PackPath = tmp,
                Passphrase = saved.Passphrase,
                Quiet = true,
                TargetDirectory = targetDirectory,
                PupilAccount = saved.PupilAccount,
                PreferredBrowser = saved.PreferredBrowser,
                InstallLauncher = false,
                CreateDesktopShortcut = false
            }, outWriter: log, errWriter: log);

            log.WriteLine(result.Success
                ? $"[BERJAYA] Senarai murid dikemas kini: {result.StudentCount} murid."
                : $"[RALAT] {result.ErrorMessage}");
            return result.ExitCode;
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    internal static byte[] Download(string link)
    {
        string url = UpdateLink.ToDirectDownload(link);
        if (url.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return File.ReadAllBytes(url);
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using var response = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxBundleBytes)
        {
            throw new InvalidDataException("Fail terlalu besar.");
        }

        byte[] bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        if (response.Content.Headers.ContentType?.MediaType == "text/html")
        {
            throw new InvalidDataException("Pautan memulangkan laman web, bukan fail. Pastikan fail dikongsi sebagai 'Sesiapa yang ada pautan'.");
        }

        return bytes;
    }

    private static Saved? Load(string storeDir)
    {
        string configPath = Path.Combine(storeDir, ConfigFileName);
        if (!File.Exists(configPath)) return null;
        byte[] json = ProtectedData.Unprotect(File.ReadAllBytes(configPath), Entropy, DataProtectionScope.LocalMachine);
        try
        {
            return JsonSerializer.Deserialize<Saved>(json);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>
    /// Copies this tool next to the launcher so the scheduled task does not depend on the USB drive.
    /// </summary>
    private static string InstallSelf(ProvisionOptions options, TextWriter log)
    {
        string self = Environment.ProcessPath ?? throw new InvalidOperationException("Laluan aplikasi tidak diketahui.");
        string installDir = options.InstallDestinationPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DELIMa Launcher");
        string target = Path.Combine(installDir, Path.GetFileName(self));
        if (string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            return target;
        }

        try
        {
            Directory.CreateDirectory(installDir);
            File.Copy(self, target, overwrite: true);
            return target;
        }
        catch (Exception ex)
        {
            log.WriteLine($"[AMARAN] Gagal menyalin alat persediaan ke {installDir}: {ex.Message}. Tugasan akan guna {self}.");
            return self;
        }
    }

    private static void Schtasks(TextWriter log, params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)!;
        string err = p.StandardError.ReadToEnd();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 && args[0] == "/Create")
        {
            log.WriteLine($"[AMARAN] Gagal mendaftar tugasan berjadual ({p.ExitCode}): {err.Trim()} — jalankan alat ini sebagai Pentadbir.");
        }
    }

    private static void RestrictToAdmins(string path)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static StreamWriter OpenLog(string storeDir)
    {
        Directory.CreateDirectory(storeDir);
        string path = Path.Combine(storeDir, LogFileName);
        bool tooBig = File.Exists(path) && new FileInfo(path).Length > 256 * 1024;
        return new StreamWriter(path, append: !tooBig) { AutoFlush = true };
    }

    internal static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
