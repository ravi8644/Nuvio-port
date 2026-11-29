using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace NuvioXbox
{
    public sealed class LocalPortal
    {
        private readonly StreamSocketListener _listener = new StreamSocketListener();
        private readonly Action<string> _onAddonUrl;
        private readonly int _port;

        public LocalPortal(int port, Action<string> onAddonUrl)
        {
            _port = port;
            _onAddonUrl = onAddonUrl;
            _listener.ConnectionReceived += OnConnectionReceived;
        }

        public async Task StartAsync()
        {
            await _listener.BindServiceNameAsync(_port.ToString());
        }

        private async void OnConnectionReceived(StreamSocketListener sender, StreamSocketListenerConnectionReceivedEventArgs args)
        {
            try
            {
                using (var reader = new DataReader(args.Socket.InputStream))
                {
                    reader.InputStreamOptions = InputStreamOptions.Partial;
                    var loaded = await reader.LoadAsync(8192);
                    var request = reader.ReadString(loaded);
                    var firstLine = request.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
                    var parts = firstLine.Split(' ');
                    var target = parts.Length > 1 ? parts[1] : "/";
                    var url = ReadQuery(target, "url");
                    if (!string.IsNullOrWhiteSpace(url))
                        _onAddonUrl(url);
                    var html = BuildPage(string.IsNullOrWhiteSpace(url) ? "" : "Add-on enviado ao Nuvio. Volte ao app e aguarde a atualização.");
                    var payload = Encoding.UTF8.GetBytes(html);
                    using (var writer = new DataWriter(args.Socket.OutputStream))
                    {
                        writer.WriteString("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                        writer.WriteBytes(payload);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                    }
                }
            }
            catch
            {
                // A conexão interrompida pelo navegador não deve fechar o portal.
            }
        }

        private static string ReadQuery(string target, string key)
        {
            var question = target.IndexOf('?');
            if (question < 0) return "";
            foreach (var item in target.Substring(question + 1).Split('&'))
            {
                var pair = item.Split(new[] { '=' }, 2);
                if (pair.Length == 2 && string.Equals(pair[0], key, StringComparison.OrdinalIgnoreCase))
                    return WebUtility.UrlDecode(pair[1]);
            }
            return "";
        }

        private static string BuildPage(string message)
        {
            return "<!doctype html><html lang='pt-BR'><meta name='viewport' content='width=device-width,initial-scale=1'><title>Nuvio Xbox</title><style>body{font-family:system-ui;background:#0b1020;color:#fff;max-width:680px;margin:40px auto;padding:20px}input,button{font-size:18px;padding:14px;border-radius:8px;border:0;width:100%;box-sizing:border-box;margin:8px 0}button{background:#70e1c1;color:#07131a;font-weight:700}small{color:#aab5ca}</style><h1>Nuvio para Xbox</h1><p>Envie um manifesto de Stremio Addon para o Xbox na mesma rede.</p><form><input name='url' type='url' placeholder='https://exemplo.com/manifest.json' required><button>Adicionar add-on</button></form><p>" + WebUtility.HtmlEncode(message) + "</p><small>Plugins Nuvio Only não podem ser executados por este cliente UWP.</small></html>";
        }
    }
}
