using Microsoft.Extensions.DependencyInjection;
using PKHeX.Core;
using PokeBank.Engine;
using PokeBank.UI.Data;

namespace PokeBank.UI;

public static class Services
{
    public static IServiceCollection AddPokeBank<TPlatform>(this IServiceCollection services) where TPlatform : class, IPlatform
    {
        GameInfo.Strings = Names.Strings;
        return services.AddScoped<BrowserStore>().AddScoped<Library>().AddScoped<Ui>().AddScoped<CloudSync>().AddScoped<Builds>().AddScoped<IPlatform, TPlatform>();
    }
}
