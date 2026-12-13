// PS5controllermapperdemo – a fizikai kontroller elrejtése a HidHideCLI.exe segítségével (szakdolgozat 6.7. alfejezet)
//
// A teljes osztály MI segítségével készült:
//   [AI2] Anthropic, Claude (Claude Opus 5.5), 2026. 10. 19.

using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace PS5controllermapperdemo.Services
{
    #region [AI2] MI-vel készült – Anthropic Claude (Claude Opus 5.5), 2026. 10. 19. – HidHideService (HidHideCLI)

    public sealed class HidHideService
    {
        private string? _hiddenInstancePath;

        public bool IsHidden => _hiddenInstancePath != null;
        public string? HiddenInstancePath => _hiddenInstancePath;

        /// <summary>A HidHideCLI.exe megkeresése a szokásos telepítési helyeken.</summary>
        public static string? FindCli()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string[] candidates =
            {
                Path.Combine(pf, "Nefarius Software Solutions", "HidHide", "x64", "HidHideCLI.exe"),
                Path.Combine(pf, "Nefarius Software Solutions e.U", "HidHide", "x64", "HidHideCLI.exe"),
                Path.Combine(pf, "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe"),
                Path.Combine(pf86, "Nefarius Software Solutions", "HidHide", "x86", "HidHideCLI.exe"),
                Path.Combine(pf86, "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        public static bool IsAdministrator()
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>
        /// A DualSense elrejtése: --inv-off, --app-reg (saját exe), --dev-hide, --cloak-on.
        /// </summary>
        public bool Hide(string hidSharpDevicePath, out string message)
        {
            string? cli = FindCli();
            if (cli == null)
            {
                message = "HidHideCLI.exe not found. Is HidHide installed?";
                return false;
            }

            if (!IsAdministrator())
            {
                message = "HidHide configuration requires administrator rights. Run the application as administrator.";
                return false;
            }

            string instance = ToInstancePath(hidSharpDevicePath);
            string exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";

            if (!Run(cli, "--inv-off", out message)) return false;
            if (!Run(cli, "--app-reg \"" + exe + "\"", out message)) return false;
            if (!Run(cli, "--dev-hide \"" + instance + "\"", out message)) return false;
            if (!Run(cli, "--cloak-on", out message)) return false;

            _hiddenInstancePath = instance;
            message = "HidHide active. Hidden: " + instance;
            return true;
        }

        /// <summary>Az elrejtés visszavonása: --dev-unhide, --cloak-off (kilépéskor automatikusan).</summary>
        public bool Unhide(out string message)
        {
            string? cli = FindCli();
            if (cli == null || _hiddenInstancePath == null)
            {
                message = "Nothing to unhide.";
                _hiddenInstancePath = null;
                return true;
            }

            bool ok = Run(cli, "--dev-unhide \"" + _hiddenInstancePath + "\"", out message);
            ok &= Run(cli, "--cloak-off", out string m2);
            message = ok ? "HidHide off. DualSense visible again." : message + " " + m2;
            _hiddenInstancePath = null;
            return ok;
        }

        /// <summary>
        /// HidSharp eszközútvonal → HidHide eszközpéldány-azonosító.
        /// Pl. \\?\hid#vid_054c&amp;pid_0ce6&amp;mi_03#7&amp;1b750923&amp;0&amp;0000#{4d1e55b2-...}
        ///   → HID\VID_054C&amp;PID_0CE6&amp;MI_03\7&amp;1B750923&amp;0&amp;0000
        /// </summary>
        public static string ToInstancePath(string devicePath)
        {
            string p = devicePath;
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal))
                p = p.Substring(4);

            // Az utolsó "#{interfész-GUID}" rész levágása
            int lastHash = p.LastIndexOf('#');
            if (lastHash > 0 && lastHash + 1 < p.Length && p[lastHash + 1] == '{')
                p = p.Substring(0, lastHash);

            return p.Replace('#', '\\').ToUpperInvariant();
        }

        private static bool Run(string cli, string args, out string message)
        {
            try
            {
                var psi = new ProcessStartInfo(cli, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    message = "Could not start HidHideCLI.";
                    return false;
                }

                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                if (!proc.WaitForExit(5000))
                {
                    try { proc.Kill(); } catch { }
                    message = "HidHideCLI timed out (" + args + ").";
                    return false;
                }

                if (proc.ExitCode != 0)
                {
                    message = "HidHideCLI " + args + " failed (exit " + proc.ExitCode + "): "
                              + (stderr + " " + stdout).Trim();
                    return false;
                }

                message = stdout.Trim();
                return true;
            }
            catch (Exception ex)
            {
                message = "HidHideCLI error: " + ex.Message;
                return false;
            }
        }
    }

    #endregion
}
