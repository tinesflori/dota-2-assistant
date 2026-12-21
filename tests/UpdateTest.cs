using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DotaAssistant;

class UpdateTest
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object GetProp(object o, string n) { return o.GetType().GetProperty(n, BindingFlags.Public | BindingFlags.Instance).GetValue(o, null); }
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

        // 1) version helpers
        Check(AppInfo.Version == "1.34.1", "AppInfo.Version = " + AppInfo.Version);
        Check(UpdateService.IsNewer("v1.5.1", "1.5.0"), "IsNewer v1.5.1 > 1.5.0");
        Check(UpdateService.IsNewer("1.6", "1.5.0"), "IsNewer 1.6 > 1.5.0");
        Check(UpdateService.IsNewer("1.10.0", "1.9.9"), "IsNewer 1.10.0 > 1.9.9");
        Check(!UpdateService.IsNewer("v1.5.0", "1.5.0"), "not newer equal versions (v-prefix ignored)");
        Check(!UpdateService.IsNewer("1.4.0", "1.5.0"), "not newer older version");
        Check(UpdateService.CompareVersions("v2.0", "2.0.0") == 0 && UpdateService.CompareVersions("1.2.3", "1.2.10") < 0, "CompareVersions details");

        // 2) JSON parsing (GitHub API /releases/latest shape)
        string sample = "{\"tag_name\":\"v9.9.9\",\"name\":\"Dota 2 Assistant v9.9.9\",\"body\":\"## Notes\\n- item one\\n- item two\",\"html_url\":\"https://github.com/tinesflori/dota-2-assistant/releases/tag/v9.9.9\",\"published_at\":\"2026-01-01T00:00:00Z\",\"assets\":[{\"name\":\"DotaAssistant_tools.zip\",\"size\":123,\"browser_download_url\":\"https://example.com/tools.zip\"},{\"name\":\"DotaAssistant_Setup.exe\",\"size\":123456789,\"browser_download_url\":\"https://example.com/DotaAssistant_Setup.exe\"}]}";
        ReleaseInfo parsed = UpdateService.ParseLatest(sample);
        Check(parsed != null && parsed.Tag == "v9.9.9" && parsed.Name == "Dota 2 Assistant v9.9.9" && parsed.Notes.Contains("item two"), "ParseLatest tag/name/notes");
        Check(parsed.Assets.Count == 2 && parsed.SetupAsset != null && parsed.SetupAsset.Name == "DotaAssistant_Setup.exe" && parsed.SetupAsset.Size == 123456789 && parsed.SetupAsset.Url == "https://example.com/DotaAssistant_Setup.exe", "ParseLatest picks Setup asset with size/url");
        Check(parsed.HtmlUrl.EndsWith("/v9.9.9"), "ParseLatest html_url");
        Check(UpdateService.ParseLatest("{\"assets\":[]}") == null && UpdateService.ParseLatest("") == null, "ParseLatest null when tag missing");

        // 3) live check against GitHub (latest is v1.4.0 or newer at this moment)
        UpdateCheckResult oldRes = UpdateService.CheckLatest("1.0.0", 15000);
        Console.WriteLine("live check (as 1.0.0): ok=" + oldRes.Ok + " err=" + oldRes.Error + " latest=" + (oldRes.Latest != null ? oldRes.Latest.Tag : "null") + " available=" + oldRes.UpdateAvailable);
        Check(oldRes.Ok && oldRes.UpdateAvailable && oldRes.Latest != null, "live GitHub check finds release (API or redirect fallback)");
        if (oldRes.Latest != null)
        {
            Check(oldRes.Latest.Tag.StartsWith("v") && UpdateService.IsNewer(oldRes.Latest.Tag, "1.0.0"), "live latest tag newer than 1.0.0: " + oldRes.Latest.Tag);
            if (oldRes.Latest.SetupAsset != null)
            {
                Check(oldRes.Latest.SetupAsset.Size > 20 * 1024 * 1024 && oldRes.Latest.SetupAsset.Url.StartsWith("https://github.com/"), "live Setup asset size/url: " + (oldRes.Latest.SetupAsset.Size / 1048576 + " MB " + oldRes.Latest.SetupAsset.Url));
                Check(!string.IsNullOrEmpty(oldRes.Latest.Notes) && oldRes.Latest.Notes.Length > 50, "live release notes present (" + (oldRes.Latest.Notes != null ? oldRes.Latest.Notes.Length : 0) + " chars)");
            }
            else
            {
                Console.WriteLine("NOTE: GitHub API fallback used (redirect only): tag=" + oldRes.Latest.Tag + " html=" + oldRes.Latest.HtmlUrl);
                Check(oldRes.Latest.HtmlUrl.Contains("/releases/tag/"), "fallback release URL: " + oldRes.Latest.HtmlUrl);
            }
            if (oldRes.Latest.ExeAsset != null)
            {
                Check(oldRes.Latest.ExeAsset.Size > 20 * 1024 * 1024 && oldRes.Latest.ExeAsset.Url.StartsWith("https://github.com/") && UpdateService.CanUseExeUpdate(oldRes.Latest), "live exe update asset size/url: " + (oldRes.Latest.ExeAsset.Size / 1048576 + " MB " + oldRes.Latest.ExeAsset.Url));
            }
            else
            {
                Console.WriteLine("NOTE: latest release has no DotaAssistant.exe asset yet (lightweight exe update appears in v1.30.0+)");
            }
            if (oldRes.Latest.ChecksumsAsset != null)
            {
                Check(oldRes.Latest.ChecksumsAsset.Url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase), "live checksum asset present: " + oldRes.Latest.ChecksumsAsset.Url);
            }
            else
            {
                Console.WriteLine("NOTE: latest release has no SHA256SUMS.txt asset yet (added in v1.32.0)");
            }
            // download cancellation must return immediately and not leave a completed installer
            string derr;
            string dpath = UpdateService.DownloadSetupFile(oldRes.Latest, null, delegate { return true; }, out derr);
            Check(dpath == null && derr.Contains("отменена"), "download cancellation: " + derr);
        }
        UpdateCheckResult curRes = UpdateService.CheckLatest(AppInfo.Version, 15000);
        Console.WriteLine("live check (as current " + AppInfo.Version + "): ok=" + curRes.Ok + " latest=" + (curRes.Latest != null ? curRes.Latest.Tag : "null") + " available=" + curRes.UpdateAvailable);
        Check(curRes.Ok && !curRes.UpdateAvailable, "current version is not older than latest GitHub release");

        // 4) UpdateForm UI: available / latest / error states + screenshots
        UpdateForm uf = new UpdateForm(false);
        uf.StartPosition = FormStartPosition.Manual;
        uf.Location = new Point(-4000, -4000);
        uf.Show();
        Application.DoEvents();
        int completedEvents = 0;
        uf.CheckCompleted += delegate { completedEvents++; };

        ReleaseInfo fake = UpdateService.ParseLatest(sample);
        UpdateCheckResult rAvail = new UpdateCheckResult();
        rAvail.Ok = true; rAvail.CurrentVersion = AppInfo.Version; rAvail.Latest = fake; rAvail.UpdateAvailable = true;
        uf.ApplyResult(rAvail);
        Application.DoEvents();
        Button btnInstall = GetField(uf, "btnInstall") as Button;
        Button btnCheck = GetField(uf, "btnCheck") as Button;
        Label lblStatus = GetField(uf, "lblStatus") as Label;
        TextBox txtNotes = GetField(uf, "txtNotes") as TextBox;
        Check(uf.IsUpdateAvailable && btnInstall.Enabled && btnInstall.Text.Contains("v9.9.9") && btnCheck.Enabled, "UpdateForm available: install button enabled (" + btnInstall.Text + ")");
        Check(lblStatus.Text.Contains("Доступно обновление") && lblStatus.Text.Contains("v9.9.9") && lblStatus.Text.Contains("v" + AppInfo.Version), "UpdateForm available status: " + lblStatus.Text);
        Check(txtNotes.Text.Contains("item two") && completedEvents == 1, "UpdateForm shows release notes and raises CheckCompleted");
        Button btnWhatsNew = GetField(uf, "btnWhatsNew") as Button;
        Label lblNotesHead = GetField(uf, "lblNotesHead") as Label;
        Check(btnWhatsNew != null && btnWhatsNew.Enabled && btnWhatsNew.Text.Contains("Что нового"), "UpdateForm has enabled 'Что нового' button with notes");
        Check(lblNotesHead != null && lblNotesHead.Text.Contains("Что нового"), "UpdateForm notes header label present");
        using (RichTextBox rtbNotes = new RichTextBox())
        {
            ReleaseNotesForm.FormatInto(rtbNotes, "## Заголовок\n- **Важно:** новая функция\n- Второй пункт", "v9.9.9");
            Check(rtbNotes.Text.Contains("Заголовок") && rtbNotes.Text.Contains("•  Важно: новая функция") && rtbNotes.Text.Contains("Второй пункт") && !rtbNotes.Text.Contains("**"), "ReleaseNotesForm formats heading/bullets/bold into clean text");
            Check(rtbNotes.Find("Важно:") >= 0 && rtbNotes.Find("Второй пункт") >= 0, "ReleaseNotesForm keeps bullet content");
        }
        using (ReleaseNotesForm rnf = new ReleaseNotesForm(fake))
            Check(rnf.Text.Contains("v9.9.9") && rnf.Controls.Count > 0, "ReleaseNotesForm instantiates for release notes");
        Shot(uf, @"C:\Temp\opencode\ui_update_available.png");

        UpdateCheckResult rLatest = new UpdateCheckResult();
        rLatest.Ok = true; rLatest.CurrentVersion = AppInfo.Version; rLatest.Latest = curRes.Latest != null ? curRes.Latest : fake; rLatest.UpdateAvailable = false;
        uf.ApplyResult(rLatest);
        Application.DoEvents();
        Check(!uf.IsUpdateAvailable && !btnInstall.Enabled && lblStatus.Text.Contains("последняя версия") && lblStatus.Text.Contains(AppInfo.VersionLabel), "UpdateForm no update: install disabled, status: " + lblStatus.Text);
        Shot(uf, @"C:\Temp\opencode\ui_update_latest.png");

        // error status
        UpdateCheckResult rErr = new UpdateCheckResult();
        rErr.Ok = false; rErr.Error = "test network error";
        uf.ApplyResult(rErr);
        Application.DoEvents();
        Check(!btnInstall.Enabled && lblStatus.Text.Contains("Не удалось проверить") && txtNotes.Text.Contains("test network error"), "UpdateForm error state: " + lblStatus.Text);
        Check(btnWhatsNew != null && !btnWhatsNew.Enabled, "UpdateForm error state disables 'Что нового'");

        // live check button path inside form
        uf.StartCheck();
        DateTime until = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < until)
        {
            Application.DoEvents();
            if (btnCheck.Enabled && !lblStatus.Text.Contains("Проверяю")) break;
            Thread.Sleep(100);
        }
        Console.WriteLine("UpdateForm live status: " + lblStatus.Text);
        Check(!lblStatus.Text.Contains("Проверяю") && (lblStatus.Text.Contains("последняя версия") || lblStatus.Text.Contains("Доступно обновление")), "UpdateForm live check finished: " + lblStatus.Text);
        uf.Close();
        uf.Dispose();

        // 5) MainForm update button + tray menu + simulated "update available"
        MainForm mf = new MainForm(true);
        IntPtr mh = mf.Handle;
        Button mBtn = GetField(mf, "btnUpdate") as Button;
        Check(mBtn != null && mBtn.Text == "↻ Обновления", "MainForm has update button in top bar");
        UpdateCheckResult rFakeAvail = new UpdateCheckResult();
        rFakeAvail.Ok = true; rFakeAvail.CurrentVersion = AppInfo.Version; rFakeAvail.Latest = fake; rFakeAvail.UpdateAvailable = true;
        Call(mf, "ApplyUpdateCheckResult", rFakeAvail, true);
        Application.DoEvents();
        Check(mBtn.Text == "⬆ Обновить v9.9.9" && mBtn.BackColor.R > 180 && mBtn.BackColor.G > 80, "MainForm update button shows orange '⬆ Обновить v9.9.9'");
        UpdateCheckResult rFakeLatest = new UpdateCheckResult();
        rFakeLatest.Ok = true; rFakeLatest.CurrentVersion = AppInfo.Version; rFakeLatest.Latest = fake; rFakeLatest.UpdateAvailable = false;
        Call(mf, "ApplyUpdateCheckResult", rFakeLatest, true);
        Application.DoEvents();
        Check(mBtn.Text == "↻ Обновления" && mBtn.BackColor.R < 100, "MainForm update button resets when no update");
        try { mf.Close(); mf.Dispose(); } catch { }

        Console.WriteLine(_fail == 0 ? "ALL UPDATE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
