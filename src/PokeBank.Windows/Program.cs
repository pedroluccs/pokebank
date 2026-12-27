using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using PokeBank.UI;
using PokeBank.UI.Data;

namespace PokeBank.Windows;

static class Program
{
    /// <summary>Os dados ficam aqui, e não ao lado do programa: atualizar ou mover a pasta não apaga nada.</summary>
    public static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PokeBank");

    [STAThread]
    static void Main(string[] args)
    {
        // "--inside <janela>": o FullDex pede o PokeBank dentro da janela dele, e não numa outra.
        var host = args is ["--inside", var id] && long.TryParse(id, out var n) && Native.IsWindow((nint)n) ? (nint)n : 0;
        // Duas janelas mexeriam nos mesmos saves. Abrir de novo só traz a primeira para a frente.
        // Dentro do FullDex é o contrário: a que estava aberta fecha.
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PokeBank.Quit");
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PokeBank.Show", out var first);
        for (var tries = 0; !first && host != 0 && tries < 50; tries++)
        {
            show.Dispose();
            quit.Set();
            Thread.Sleep(100);
            show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PokeBank.Show", out first);
        }
        if (!first)
        {
            Native.AllowSetForegroundWindow(-1);
            show.Set();
            return;
        }
        quit.Reset();
        ApplicationConfiguration.Initialize();
        var window = new MainWindow(host);
        _ = window.Handle; // sem isto, a janela filha não aparece no Run
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.BringUp(), null, -1, false);
        var leave = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => window.BeginInvoke(window.Close), null, -1, true);
        Application.Run(window);
        wait.Unregister(null);
        leave.Unregister(null);
        show.Dispose();
    }
}

static class Native
{
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] public static extern bool GetClientRect(nint window, out Rect rect);
}

sealed class MainWindow : Form
{
    private static readonly Color Night = Color.FromArgb(0x14, 0x12, 0x1d);

    private const int Child = 0x40000000, ClipSiblings = 0x04000000, ClipChildren = 0x02000000, Popup = unchecked((int)0x80000000), AppWindow = 0x40000;
    private readonly nint _host;
    private Size _hostSize;

    public MainWindow(nint host)
    {
        _host = host;
        Text = "PokeBank";
        BackColor = Night;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(400, 500);
        StartPosition = FormStartPosition.CenterScreen;
        if (host == 0) WindowState = FormWindowState.Maximized;
        else
        {
            // (TopLevel desligado: senão o Windows Forms solta a janela da do FullDex logo depois de criá-la.)
            (TopLevel, FormBorderStyle, MinimumSize, StartPosition) = (false, FormBorderStyle.None, Size.Empty, FormStartPosition.Manual);
            Fit();
            // Acompanha o tamanho da janela do FullDex, e não sobrevive a ela.
            var follow = new System.Windows.Forms.Timer { Interval = 100, Enabled = true };
            follow.Tick += (_, _) => { if (Native.IsWindow(host)) Fit(); else Application.Exit(); };
        }

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddSingleton(this);
        services.AddPokeBank<WindowsPlatform>();
        var view = new BlazorWebView { Dock = DockStyle.Fill, BackColor = Night, HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"), Services = services.BuildServiceProvider() };
        view.RootComponents.Add<UI.App>("#app");
        view.RootComponents.Add<HeadOutlet>("head::after");
        view.BlazorWebViewInitializing += (_, e) => e.UserDataFolder = Program.DataFolder;
        view.BlazorWebViewInitialized += (_, e) =>
        {
            e.WebView.DefaultBackgroundColor = Night;
            e.WebView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false; // F5 e Ctrl+P são do navegador, não do app
            e.WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            e.WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            e.WebView.Focus();
        };
        Controls.Add(view);
    }

    public bool Inside => _host != 0;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            if (_host == 0) return p;
            p.Style = p.Style & ~Popup | Child | ClipSiblings | ClipChildren;
            p.ExStyle &= ~AppWindow;
            p.Parent = _host;
            return p;
        }
    }

    private void Fit()
    {
        Native.GetClientRect(_host, out var r);
        var size = new Size(r.Right, r.Bottom);
        if (size == _hostSize || size.IsEmpty) return;
        _hostSize = size;
        Bounds = new Rectangle(Point.Empty, size);
    }

    public void BringUp() => BeginInvoke(() =>
    {
        if (Inside) { Native.SetForegroundWindow(_host); return; }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized;
        Activate();
    });
}

sealed class WindowsPlatform(MainWindow window) : IPlatform
{
    public bool IsApp => true;
    public bool CanLeave => window.Inside;
    public void Leave() => window.BeginInvoke(window.Close);

    public Task SaveFileAsync(string name, byte[] bytes) => window.InvokeAsync(() =>
    {
        using var dialog = new SaveFileDialog { FileName = name, Filter = "Todos os arquivos|*.*", OverwritePrompt = true };
        if (dialog.ShowDialog(window) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, bytes);
    });
}
