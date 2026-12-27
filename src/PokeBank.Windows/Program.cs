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
    static void Main()
    {
        // Duas janelas mexeriam nos mesmos saves. Abrir de novo só traz a primeira para a frente.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PokeBank.Show", out var first);
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            show.Set();
            return;
        }
        ApplicationConfiguration.Initialize();
        var window = new MainWindow();
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.BringUp(), null, -1, false);
        Application.Run(window);
        wait.Unregister(null);
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

sealed class MainWindow : Form
{
    private static readonly Color Night = Color.FromArgb(0x14, 0x12, 0x1d);

    public MainWindow()
    {
        Text = "PokeBank";
        BackColor = Night;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(400, 500);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddSingleton<Form>(this);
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
        };
        Controls.Add(view);
    }

    public void BringUp() => BeginInvoke(() =>
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized;
        Activate();
    });
}

sealed class WindowsPlatform(Form window) : IPlatform
{
    public bool IsApp => true;

    public Task SaveFileAsync(string name, byte[] bytes) => window.InvokeAsync(() =>
    {
        using var dialog = new SaveFileDialog { FileName = name, Filter = "Todos os arquivos|*.*", OverwritePrompt = true };
        if (dialog.ShowDialog(window) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, bytes);
    });
}
