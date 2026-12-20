using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DotaAssistant;

class VoiceTest
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    static void Shot(Form f, string path)
    {
        RECT r; GetWindowRect(f.Handle, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        using (Bitmap bmp = new Bitmap(w, hh))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(60, 90, 60));
                IntPtr hdc = g.GetHdc();
                PrintWindow(f.Handle, hdc, 2);
                g.ReleaseHdc(hdc);
            }
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        string denisOnnx = Path.Combine(VoiceService.PiperDir, "voices", "ru_RU-denis-medium.onnx");
        string denisBak = denisOnnx + ".testbak";
        try
        {
            // 1) all 4 Piper voices present and selectable
            Check(VoiceService.HasPiperEngine, "Piper engine present");
            foreach (string id in new string[] { "irina", "denis", "dmitri", "ruslan" })
            {
                Check(VoiceService.HasPiperModel(id), "model installed: " + id + " (" + VoiceService.PiperDisplayName(id) + ")");
                VoiceService.SetVoice(id); VoiceService.Reset();
                Check(VoiceService.IsAvailable && VoiceService.StatusText.Contains(VoiceService.PiperDisplayName(id).Split(' ')[0]), "select+status " + id + ": " + VoiceService.StatusText);
            }
            List<VoiceOption> opts = VoiceService.GetVoiceOptions();
            int piperCount = 0;
            foreach (VoiceOption o in opts) if (o.IsPiper) piperCount++;
            Check(piperCount == 4, "GetVoiceOptions has 3+1 Piper voices (count=" + piperCount + ", total=" + opts.Count + ")");
            Check(opts.Count > 0 && opts[0].Id == "auto", "auto option first: " + opts[0].Title);
            VoiceOption denis = VoiceService.FindOption("denis");
            Check(denis != null && denis.IsPiper && denis.Title.Contains("Денис") && VoiceService.IsOptionInstalled(denis) && VoiceService.OptionStatusText(denis) == "установлен", "denis option installed: " + (denis != null ? denis.Title + " / " + VoiceService.OptionStatusText(denis) : "null"));

            // auto resolves to Irina when no Russian SAPI voice
            VoiceService.SetVoice("auto"); VoiceService.Reset();
            Check(VoiceService.IsAvailable, "auto voice available: " + VoiceService.StatusText);
            Console.WriteLine("auto status: " + VoiceService.StatusText + " | SAPI ru voices: " + VoiceService.GetInstalledSapiRussianVoices().Count);

            // 2) DownloadVoice for already installed voice returns quickly
            string derr = ""; List<string> dlog = new List<string>();
            bool dok = VoiceService.DownloadVoice("denis", delegate(string m) { dlog.Add(m); }, delegate(int p) { }, out derr);
            Check(dok && derr == "" && dlog.Count > 0 && dlog[dlog.Count - 1].Contains("уже установлен"), "DownloadVoice installed denis returns ok quickly: " + (dlog.Count > 0 ? dlog[dlog.Count - 1] : ""));

            // 3) VoiceManagerForm selection + statuses + screenshot
            VoiceService.SetVoice("auto"); VoiceService.Reset();
            AppSettings vs = new AppSettings(); vs.VoiceName = "auto";
            VoiceManagerForm vf = new VoiceManagerForm(vs);
            vf.StartPosition = FormStartPosition.Manual;
            vf.Location = new Point(-4000, -4000);
            vf.Show();
            Application.DoEvents();
            Thread.Sleep(250);
            Application.DoEvents();
            Check(vf.SelectedVoiceId == "auto", "VoiceManager selects current setting: " + vf.SelectedVoiceId);
            Button btnDownload = GetField(vf, "btnDownload") as Button;
            Button btnTest = GetField(vf, "btnTest") as Button;
            Label lblStatus = GetField(vf, "lblStatus") as Label;
            Label lblCurrent = GetField(vf, "lblCurrent") as Label;
            Check(btnDownload != null && !btnDownload.Enabled && btnTest.Enabled, "auto selected: download disabled (nothing to download), test enabled");
            vf.SelectVoice("denis");
            Application.DoEvents();
            Check(vf.SelectedVoiceId == "denis" && !btnDownload.Enabled && lblStatus.Text.Contains("установлен") && lblStatus.Text.Contains("Денис"), "installed denis: status=" + lblStatus.Text);
            Shot(vf, @"C:\Temp\opencode\ui_voices.png");

            // simulate missing voice: download button becomes enabled, status shows ~13 MB
            bool moved = false;
            try
            {
                if (File.Exists(denisOnnx)) { File.Move(denisOnnx, denisBak); moved = true; }
                vf.SelectVoice("denis");
                Application.DoEvents();
                Check(!VoiceService.HasPiperModel("denis") && btnDownload.Enabled && lblStatus.Text.Contains("не установлен") && lblStatus.Text.Contains("13 МБ"), "missing denis: download enabled, status=" + lblStatus.Text);
                Shot(vf, @"C:\Temp\opencode\ui_voices_download.png");
                VoiceService.SetVoice("denis"); VoiceService.Reset();
                Check(!VoiceService.IsAvailable && VoiceService.StatusText.Contains("не установлен"), "selected missing voice: IsAvailable=false, status=" + VoiceService.StatusText);
            }
            finally
            {
                if (moved && File.Exists(denisBak)) { if (File.Exists(denisOnnx)) File.Delete(denisOnnx); File.Move(denisBak, denisOnnx); }
                VoiceService.Reset();
                vf.SelectVoice("denis");
                Application.DoEvents();
            }
            Check(VoiceService.HasPiperModel("denis") && !btnDownload.Enabled, "denis restored after simulation");

            // apply selection through form (SaveAndApply): settings saved + service switched
            VoiceOption optDenis = VoiceService.FindOption("denis");
            Call(vf, "SaveAndApply", optDenis);
            Application.DoEvents();
            Check(vs.VoiceName == "denis" && VoiceService.SelectedVoiceId == "denis" && VoiceService.IsAvailable && VoiceService.StatusText.Contains("Денис"), "SaveAndApply denis: setting=" + vs.VoiceName + " status=" + VoiceService.StatusText);
            Check(lblCurrent.Text.Contains("Денис"), "current label updated: " + lblCurrent.Text);
            vf.Close();
            vf.Dispose();

            // 4) SettingsForm still fits and shows voice buttons
            SettingsForm sf = new SettingsForm(new AppSettings());
            sf.StartPosition = FormStartPosition.Manual;
            sf.Location = new Point(-4000, -4000);
            sf.Show();
            Application.DoEvents();
            Thread.Sleep(250);
            Application.DoEvents();
            Size cs = sf.ClientSize;
            Console.WriteLine("settings client size: " + cs);
            Check(cs.Height == 760 && cs.Width == 620, "SettingsForm compact size after AI removal: " + cs);
            Shot(sf, @"C:\Temp\opencode\ui_settings_v160.png");
            sf.Close(); sf.Dispose();

            VoiceService.SetVoice("auto"); VoiceService.Reset();
        }
        finally
        {
            try { if (File.Exists(denisBak) && !File.Exists(denisOnnx)) File.Move(denisBak, denisOnnx); } catch { }
            try { VoiceService.SetVoice("auto"); VoiceService.Reset(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL VOICE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
