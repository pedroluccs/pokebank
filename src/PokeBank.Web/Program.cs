using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using PokeBank.UI;
using PokeBank.UI.Data;

if (OperatingSystem.IsBrowser()) PokeBank.Engine.BrowserCrypto.Install();
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddPokeBank<WebPlatform>();
await builder.Build().RunAsync();

sealed class WebPlatform(BrowserStore store) : IPlatform
{
    public bool IsApp => false;
    public Task SaveFileAsync(string name, byte[] bytes) => store.DownloadAsync(name, bytes);
}
