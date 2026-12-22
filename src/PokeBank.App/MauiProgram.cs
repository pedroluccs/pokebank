using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView.Maui;
using PokeBank.UI;
using PokeBank.UI.Data;

namespace PokeBank.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<MobileApp>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddPokeBank<MobilePlatform>();
        return builder.Build();
    }
}

public sealed class MobileApp : Application
{
    protected override Window CreateWindow(IActivationState? state)
    {
        var view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(UI.App) });
        view.RootComponents.Add(new RootComponent { Selector = "head::after", ComponentType = typeof(HeadOutlet) });
        var page = new ContentPage { Content = view };
        page.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#e9edf1"), Color.FromArgb("#0f141b"));
#if IOS
        // A página usa a tela toda e respeita o recorte pelo CSS (safe-area-inset).
        page.SafeAreaEdges = SafeAreaEdges.None;
        view.BlazorWebViewInitialized += (_, e) =>
            e.WebView.ScrollView.ContentInsetAdjustmentBehavior = UIKit.UIScrollViewContentInsetAdjustmentBehavior.Never;
#else
        page.SafeAreaEdges = SafeAreaEdges.All;
#endif
        return new Window(page) { Title = "PokeBank" };
    }
}

/// <summary>Nos apps, exportar abre a folha de compartilhar: dali vai para Arquivos, Drive, emulador etc.</summary>
public sealed class MobilePlatform : IPlatform
{
    public bool IsApp => true;

    public async Task SaveFileAsync(string name, byte[] bytes)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, name);
        await File.WriteAllBytesAsync(path, bytes);
        await MainThread.InvokeOnMainThreadAsync(() => Share.RequestAsync(new ShareFileRequest(name, new ShareFile(path))));
    }
}
