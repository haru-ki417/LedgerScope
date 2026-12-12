using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using LedgerScope.Web;
using LedgerScope.Web.State;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddSingleton<BrowserIo>();
builder.Services.AddSingleton<BookState>();
await builder.Build().RunAsync();
