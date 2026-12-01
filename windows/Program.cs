using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using IAsyncOpResult = Windows.Foundation.IAsyncOperation<Windows.Security.Credentials.UI.UserConsentVerificationResult>;
using Windows.Security.Credentials.UI;

namespace CarlucciHome;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

static class Paths
{
    public static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarlucciHome");
    public static readonly string Web = Path.Combine(Data, "web");
    public static readonly string Engine = Path.Combine(Data, "motore");
    public static readonly string Temp = Path.Combine(Path.GetTempPath(), "CarlucciHome");
}

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(242, 243, 247);
    public static readonly Color Accent = Color.FromArgb(59, 91, 219);
    public static readonly Color Ink = Color.FromArgb(16, 22, 47);
}

public class MainForm : Form
{
    const string Host = "carluccihome.app";
    public static CoreWebView2Environment Env;

    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    bool minimized;

    public MainForm()
    {
        Text = "Carlucci'sHome";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        BackColor = Theme.Bg;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1120, 840);
        MinimumSize = new Size(420, 620);
        web.DefaultBackgroundColor = Theme.Bg;
        Controls.Add(web);
        Load += async (_, _) => await StartAsync();
        Resize += (_, _) => OnWindowStateChanged();
    }

    async Task StartAsync()
    {
        try
        {
            ExtractWebApp();
            Env = await CoreWebView2Environment.CreateAsync(null, Paths.Engine);
            await web.EnsureCoreWebView2Async(Env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "Per funzionare, Carlucci'sHome usa il componente Microsoft Edge WebView2, che su questo PC non c'è.\n\n" +
                "Si scarica gratis da Microsoft: cerca \"WebView2 Runtime\" e installa la versione \"Evergreen Bootstrapper\".",
                "Carlucci'sHome", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close(); return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossibile avviare l'app:\n" + ex.Message, "Carlucci'sHome",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close(); return;
        }

        var cw = web.CoreWebView2;
        cw.SetVirtualHostNameToFolderMapping(Host, Paths.Web, CoreWebView2HostResourceAccessKind.Allow);
        cw.Settings.AreDevToolsEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        cw.Settings.IsGeneralAutofillEnabled = false;

        string bio = "none";
        try
        {
            var a = await UserConsentVerifier.CheckAvailabilityAsync();
            if (a == UserConsentVerifierAvailability.Available) bio = "windowsHello";
        }
        catch { }

        await cw.AddScriptToExecuteOnDocumentCreatedAsync(
            "window.__NATIVE_IOS__=true;window.__PLATFORM__='windows';window.__APP_ICON__='AppIcon';" +
            $"window.__BIOMETRY__='{bio}';" +
            "window.webkit={messageHandlers:{native:{postMessage:function(m){window.chrome.webview.postMessage(m);}}}};");

        cw.WebMessageReceived += OnMessage;
        cw.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
        cw.NavigationStarting += (_, e) =>
        {
            var u = e.Uri ?? "";
            if (u.StartsWith("https://" + Host + "/") || u.StartsWith("about:") || u.StartsWith("data:") || u.StartsWith("blob:")) return;
            e.Cancel = true; OpenExternal(u);
        };

        web.Source = new Uri($"https://{Host}/index.html");
    }

    static void ExtractWebApp()
    {
        if (Directory.Exists(Paths.Web)) Directory.Delete(Paths.Web, true);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith("web/")) continue;
            var rel = name.Substring(4).Replace('\\', '/');
            var target = Path.Combine(Paths.Web, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using var src = asm.GetManifestResourceStream(name);
            using var dst = File.Create(target);
            src.CopyTo(dst);
        }
    }

    static void OpenExternal(string uri)
    {
        if (string.IsNullOrEmpty(uri)) return;
        if (!(uri.StartsWith("http://") || uri.StartsWith("https://") || uri.StartsWith("mailto:") || uri.StartsWith("tel:"))) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    void Js(string code)
    {
        try { _ = web.CoreWebView2?.ExecuteScriptAsync(code); } catch { }
    }

    // Ridurre a icona = uscire dall'app: si blocca, e al ritorno chiede Windows Hello
    void OnWindowStateChanged()
    {
        if (WindowState == FormWindowState.Minimized && !minimized)
        {
            minimized = true;
            Js("window.onAppBackground && window.onAppBackground()");
        }
        else if (WindowState != FormWindowState.Minimized && minimized)
        {
            minimized = false;
            Js("window.onAppForeground && window.onAppForeground()");
        }
    }

    async void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement;
            switch (Str(m, "action"))
            {
                case "saveFile": SaveFile(Str(m, "name"), Str(m, "data")); break;
                case "preview": ShowPreview(m); break;
                case "print": new PrintForm(Str(m, "html")).Show(this); break;
                case "biometric": await Authenticate(Str(m, "reason")); break;
            }
        }
        catch (Exception ex)
        {
            Js("toast(" + JsonSerializer.Serialize("❌ " + ex.Message) + ")");
        }
    }

    static string Str(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

    void SaveFile(string name, string b64)
    {
        if (string.IsNullOrEmpty(b64)) return;
        var data = Convert.FromBase64String(b64);
        var ext = Path.GetExtension(name);
        using var dlg = new SaveFileDialog
        {
            Title = "Salva",
            FileName = SafeName(name),
            Filter = (string.IsNullOrEmpty(ext) ? "" : $"File {ext.TrimStart('.').ToUpper()}|*{ext}|") + "Tutti i file|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(dlg.FileName, data);
        Js("toast(" + JsonSerializer.Serialize("✅ Salvato in " + Path.GetFileName(Path.GetDirectoryName(dlg.FileName))) + ")");
    }

    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "allegato";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name;
    }

    void ShowPreview(JsonElement m)
    {
        var files = new List<(string Name, byte[] Data)>();
        if (m.TryGetProperty("files", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var f in arr.EnumerateArray())
            {
                var b64 = Str(f, "data");
                if (string.IsNullOrEmpty(b64)) continue;
                files.Add((SafeName(Str(f, "name")), Convert.FromBase64String(b64)));
            }
        if (files.Count == 0) return;
        int index = m.TryGetProperty("index", out var iv) && iv.ValueKind == JsonValueKind.Number ? iv.GetInt32() : 0;
        new PreviewForm(files, Math.Clamp(index, 0, files.Count - 1)).Show(this);
    }

    async Task Authenticate(string reason)
    {
        bool ok = false;
        try
        {
            if (string.IsNullOrEmpty(reason)) reason = "Sblocca Carlucci'sHome";
            // Su desktop la finestra di Windows Hello va legata alla nostra finestra, altrimenti può finire dietro
            IAsyncOpResult op = null;
            var interop = typeof(UserConsentVerifier).Assembly.GetType("Windows.Security.Credentials.UI.UserConsentVerifierInterop");
            var mi = interop?.GetMethod("RequestVerificationForWindowAsync", new[] { typeof(IntPtr), typeof(string) });
            if (mi != null) op = mi.Invoke(null, new object[] { Handle, reason }) as IAsyncOpResult;
            op ??= UserConsentVerifier.RequestVerificationAsync(reason);
            ok = await op == UserConsentVerificationResult.Verified;
        }
        catch { ok = false; }
        Activate();
        Js($"window.onBiometric && window.onBiometric({(ok ? "true" : "false")})");
    }
}

/// Anteprima degli allegati: si scorre tra tutti, e si salva o si apre solo se si vuole.
public class PreviewForm : Form
{
    static readonly string[] Viewable = { ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".txt", ".csv", ".json", ".xml" };

    readonly List<string> paths = new();
    int index;
    readonly WebView2 view = new() { Dock = DockStyle.Fill };
    readonly Label title = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Button prev, next;

    public PreviewForm(List<(string Name, byte[] Data)> files, int start)
    {
        Text = "Anteprima - Carlucci'sHome";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        BackColor = Theme.Bg;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(980, 820);
        MinimumSize = new Size(480, 400);
        KeyPreview = true;

        var dir = Path.Combine(Paths.Temp, "anteprima", Guid.NewGuid().ToString("N"));
        for (int i = 0; i < files.Count; i++)
        {
            var sub = Path.Combine(dir, i.ToString());
            Directory.CreateDirectory(sub);
            var p = Path.Combine(sub, files[i].Name);
            File.WriteAllBytes(p, files[i].Data);
            paths.Add(p);
        }
        index = start;

        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Height = 56, ColumnCount = 5, RowCount = 1,
            Padding = new Padding(10, 9, 10, 9), BackColor = Color.White,
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        prev = Btn("‹", false); prev.Click += (_, _) => Go(-1);
        next = Btn("›", false); next.Click += (_, _) => Go(1);
        title.Font = new Font("Segoe UI Semibold", 11f);
        title.ForeColor = Theme.Ink;
        title.Padding = new Padding(6, 0, 6, 0);
        var save = Btn("Salva una copia…", true); save.Click += (_, _) => SaveCopy();
        var open = Btn("Apri con…", false); open.Click += (_, _) => OpenWithDefault();
        bar.Controls.Add(prev, 0, 0); bar.Controls.Add(next, 1, 0); bar.Controls.Add(title, 2, 0);
        bar.Controls.Add(open, 3, 0); bar.Controls.Add(save, 4, 0);

        view.DefaultBackgroundColor = Theme.Bg;
        Controls.Add(view);
        Controls.Add(bar);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Left) Go(-1);
            else if (e.KeyCode == Keys.Right) Go(1);
            else if (e.KeyCode == Keys.Escape) Close();
        };
        Load += async (_, _) =>
        {
            await view.EnsureCoreWebView2Async(MainForm.Env);
            view.CoreWebView2.Settings.AreDevToolsEnabled = false;
            view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            Show(index);
        };
        FormClosed += (_, _) => { try { Directory.Delete(dir, true); } catch { } };
    }

    static Button Btn(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, Dock = DockStyle.Fill, AutoSize = true, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", text.Length == 1 ? 15f : 10f),
            BackColor = primary ? Theme.Accent : Color.FromArgb(237, 241, 255),
            ForeColor = primary ? Color.White : Theme.Accent,
            Margin = new Padding(4, 0, 4, 0), Padding = new Padding(10, 0, 10, 0), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    void Go(int d)
    {
        int n = index + d;
        if (n < 0 || n >= paths.Count) return;
        Show(n);
    }

    void Show(int i)
    {
        index = i;
        var p = paths[i];
        title.Text = paths.Count > 1 ? $"{Path.GetFileName(p)}   ·   {i + 1} di {paths.Count}" : Path.GetFileName(p);
        prev.Visible = next.Visible = paths.Count > 1;
        prev.Enabled = i > 0; next.Enabled = i < paths.Count - 1;
        if (view.CoreWebView2 == null) return;
        var ext = Path.GetExtension(p).ToLowerInvariant();
        if (Array.IndexOf(Viewable, ext) >= 0)
        {
            view.CoreWebView2.Navigate(new Uri(p).AbsoluteUri);
        }
        else
        {
            var name = System.Net.WebUtility.HtmlEncode(Path.GetFileName(p));
            view.CoreWebView2.NavigateToString(
                "<html><body style=\"margin:0;height:100vh;display:flex;align-items:center;justify-content:center;" +
                "background:#F2F3F7;font-family:Segoe UI,sans-serif;color:#10162F;text-align:center\"><div>" +
                "<div style=\"font-size:56px\">📄</div>" +
                $"<div style=\"font-size:20px;font-weight:600;margin:12px 0 6px\">{name}</div>" +
                "<div style=\"color:#6B7185;font-size:15px\">L'anteprima di questo tipo di file non è disponibile qui.<br>" +
                "Usa <b>Apri con…</b> per vederlo con il programma del PC, o <b>Salva una copia</b>.</div></div></body></html>");
        }
    }

    void SaveCopy()
    {
        var p = paths[index];
        var ext = Path.GetExtension(p);
        using var dlg = new SaveFileDialog
        {
            Title = "Salva una copia", FileName = Path.GetFileName(p),
            Filter = (string.IsNullOrEmpty(ext) ? "" : $"File {ext.TrimStart('.').ToUpper()}|*{ext}|") + "Tutti i file|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) File.Copy(p, dlg.FileName, true);
    }

    void OpenWithDefault()
    {
        try { Process.Start(new ProcessStartInfo(paths[index]) { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + paths[index])); } catch { }
        }
    }
}

/// Stampa dell'elenco documenti con la finestra di stampa di Windows.
public class PrintForm : Form
{
    readonly WebView2 view = new() { Dock = DockStyle.Fill };

    public PrintForm(string html)
    {
        Text = "Stampa elenco - Carlucci'sHome";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(900, 760);
        Controls.Add(view);
        Load += async (_, _) =>
        {
            await view.EnsureCoreWebView2Async(MainForm.Env);
            bool printed = false;
            view.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                if (printed) return; printed = true;
                view.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
            };
            view.CoreWebView2.NavigateToString(string.IsNullOrEmpty(html) ? "<html></html>" : html);
        };
    }
}
