using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.Services;
using RailReader2.Views;
using SkiaSharp;

namespace RailReader2.UiTests;

/// <summary>Settings ▸ AI Assistant ▸ "Straighten blocks on tilted pages" (#325).</summary>
public class VlmStraightenTests
{
    [Fact]
    public void The_setting_is_off_at_first_and_is_remembered() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var settings = new SettingsWindow { DataContext = app.Vm };
        settings.Show(app.Window);
        settings.SelectTab("AI Assistant");
        UiThread.Pump();
        var check = settings.FindIn<CheckBox>("VlmStraightenBlocks");
        var note = settings.FindIn<TextBlock>("VlmStraightenNote");
        Assert.False(check.IsChecked);
        Assert.False(note.IsVisible);

        check.IsChecked = true;
        UiThread.Pump();
        Assert.True(VlmPreferences.Load().StraightenBlocks);
        Assert.Equal(app.Vm.ActiveLayoutArchitecture != LayoutModelArchitecture.PPDocLayoutV4, note.IsVisible);
        settings.Close();
    });

    [Fact]
    public void The_model_gets_a_straightened_block_only_when_asked() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        using var model = new StubVisionModel();
        app.Vm.AppConfig.VlmEndpoint = model.Url;
        app.Vm.AppConfig.VlmModel = "stub";
        app.Open(app.WritePdf(1));
        var block = new LayoutBlock { BBox = new BBox(72, 76, 400, 100) };

        var plain = Send();
        app.Vm.VlmPrefs.StraightenBlocks = true;
        var straightened = Send();

        // An 8° correction of a wide block makes its crop clearly taller.
        Assert.True(straightened.Height > plain.Height * 1.2, $"{plain} became {straightened}");

        SKSizeI Send()
        {
            // The app's own analysis may replace this one at any time, but not before the call below has
            // read it: that happens before its first await.
            var view = app.Vm.Controller.FocusedViewport!;
            typeof(RailReader.Core.DocumentModel)
                .GetMethod("SetAnalysis", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(view.Owner, [view.CurrentPage, view.AnalysisParams, new PageAnalysis
                {
                    PageWidth = 612, PageHeight = 792, Blocks = [block],
                    Geometry = new PageGeometry(-8, 0.999f, 0, 0, 0),
                }]);
            UiThread.Wait(app.Vm.CopyBlockWithAction(block, VlmService.BlockAction.LaTeX), "the vision model's answer");
            using var image = SKBitmap.Decode(model.LastImage);
            return new SKSizeI(image.Width, image.Height);
        }
    });

    /// <summary>An OpenAI-compatible server on this machine that keeps the last image it was sent.</summary>
    private sealed class StubVisionModel : IDisposable
    {
        private readonly HttpListener _listener = new();

        public string Url { get; }
        public byte[] LastImage { get; private set; } = [];

        public StubVisionModel()
        {
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                Url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/v1";
            }
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _ = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext request;
                try { request = await _listener.GetContextAsync(); }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                using var reader = new StreamReader(request.Request.InputStream);
                // JSON may escape the '+' of base64.
                var body = Regex.Unescape(await reader.ReadToEndAsync());
                LastImage = Convert.FromBase64String(Regex.Match(body, "data:image/png;base64,([A-Za-z0-9+/=]+)").Groups[1].Value);
                request.Response.ContentType = "application/json";
                request.Response.Close(Encoding.UTF8.GetBytes(
                    """{"id":"1","object":"chat.completion","created":1,"model":"stub","choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"x"}}]}"""), false);
            }
        }

        public void Dispose() => _listener.Close();
    }
}
