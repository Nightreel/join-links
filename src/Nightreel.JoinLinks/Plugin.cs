using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Nightreel.JoinLinks;

/// <summary>What the owner sets once.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the address people reach this server at. It goes into every link.</summary>
    public string ServerAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets the page a link opens. Any app that reads PROTOCOL.md may stand here.</summary>
    public string LinkPage { get; set; } = "https://go.nightreel.ca/";
}

/// <summary>Join Links for Jellyfin.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths paths, IXmlSerializer xml)
        : base(paths, xml)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Join Links";

    public override string Description => "Make a one-time link that adds this server to an app and signs one person in.";

    public override Guid Id => new("6f0c0f0e-5f0b-4d0e-9b43-3b0f6a1c7d52");

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo { Name = "JoinLinks", EmbeddedResourcePath = "Nightreel.JoinLinks.Web.page.html", EnableInMainMenu = true, DisplayName = "Join Links", MenuIcon = "link" },
        new PluginPageInfo { Name = "JoinLinksPage.js", EmbeddedResourcePath = "Nightreel.JoinLinks.Web.page.js" },
        new PluginPageInfo { Name = "JoinLinksQr.js", EmbeddedResourcePath = "Nightreel.JoinLinks.Web.qrcode.js" }
    ];
}

/// <summary>Registers the one store all requests share.</summary>
public class Registrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        // (Made on first use: the plugin and its folder exist by then.)
        serviceCollection.AddSingleton(_ => new LinkStore(Path.Combine(Plugin.Instance!.DataFolderPath, "links.json"), TimeProvider.System));
    }
}
