using System.Net.Http;
using System.Xml;

namespace Jpixel;

internal sealed partial class Island
{
    static readonly HttpClient newsClient = new() { Timeout = TimeSpan.FromSeconds(12) };

    void RenderNews()
    {
        var address = new TextBox
        {
            Width = Px(530), Text = settings.NewsFeed, PlaceholderText = "Enter an HTTPS RSS or Atom feed address",
            BackColor = Surface, ForeColor = TextColor
        };
        var articles = new List<(string Title, Uri? Url)>();
        var list = IntegrationList();
        body.Controls.Add(address);
        var buttons = new FlowLayoutPanel { Width = Px(530), Height = Px(42) };
        var load = Button("Load feed", LoadFeed);
        buttons.Controls.Add(load);
        buttons.Controls.Add(Button("Open article", OpenArticle));
        body.Controls.Add(buttons);
        body.Controls.Add(list);
        list.DoubleClick += (_, _) => OpenArticle();
        if (settings.NewsFeed.Length > 0) LoadFeed();

        void OpenArticle()
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < articles.Count &&
                articles[list.SelectedIndex].Url is { Scheme: "https" } url)
                OpenAddress(url.AbsoluteUri, articles[list.SelectedIndex].Title);
        }

        async void LoadFeed()
        {
            if (!address.Enabled) return;
            list.Items.Clear();
            articles.Clear();
            if (!Uri.TryCreate(address.Text.Trim(), UriKind.Absolute, out var feed) || feed.Scheme != "https")
            {
                list.Items.Add("Enter an HTTPS feed address.");
                return;
            }
            address.Enabled = false;
            try
            {
                using var stream = await newsClient.GetStreamAsync(feed);
                using var xml = XmlReader.Create(stream, new XmlReaderSettings
                {
                    Async = true, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 2_000_000
                });
                var document = await System.Xml.Linq.XDocument.LoadAsync(xml, System.Xml.Linq.LoadOptions.None, CancellationToken.None);
                if (list.IsDisposed) return;
                foreach (var item in document.Descendants().Where(node => node.Name.LocalName is "item" or "entry").Take(40))
                {
                    var title = item.Elements().FirstOrDefault(node => node.Name.LocalName == "title")?.Value;
                    var link = item.Elements().FirstOrDefault(node => node.Name.LocalName == "link");
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    Uri.TryCreate(feed, link?.Attribute("href")?.Value ?? link?.Value, out var url);
                    articles.Add((title, url));
                    list.Items.Add(title);
                }
                if (articles.Count == 0) list.Items.Add("No articles found in this feed.");
                else { settings.NewsFeed = feed.AbsoluteUri; Save(); }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or XmlException or IOException)
            {
                if (!list.IsDisposed) list.Items.Add("Could not read this feed.");
            }
            finally { if (!address.IsDisposed) address.Enabled = true; }
        }
    }
}

