using System.Runtime.InteropServices.JavaScript;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Gallery.Browser;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

var host = builder.Build();

// BubuUI.Rendering.Web uses [JSImport("...", "./vello-web.js")]. .NET 11 requires
// ES6 modules to be explicitly imported before any JSImport call can bind to them.
// The module name must match the JSImport specifier exactly; the URL is resolved
// against the app base (the file is served from wwwroot).
if (OperatingSystem.IsBrowser())
{
    await JSHost.ImportAsync("./vello-web.js", "../vello-web.js");
}

await host.RunAsync();
