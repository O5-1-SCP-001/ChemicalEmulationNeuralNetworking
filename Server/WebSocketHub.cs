using System;
using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CHEMICALEMULATION.Server
{
    // WebSocketHub manages subscribers per channel and broadcasts messages.
    // It keeps a concurrent dictionary of channels -> (id -> WebSocket) so sockets can be removed when closed.
    public sealed class WebSocketHub : IDisposable
    {
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, WebSocket>> _channels = new();

        public string Subscribe(string channel, WebSocket socket)
        {
            var dict = _channels.GetOrAdd(channel, _ => new ConcurrentDictionary<string, WebSocket>());
            var id = Guid.NewGuid().ToString("D");
            dict[id] = socket;
            return id;
        }

        public void Unsubscribe(string channel, string id)
        {
            if (_channels.TryGetValue(channel, out var dict))
            {
                dict.TryRemove(id, out var _);
                if (dict.IsEmpty) _channels.TryRemove(channel, out var _);
            }
        }

        public async Task BroadcastAsync(string channel, string message, CancellationToken ct = default)
        {
            if (!_channels.TryGetValue(channel, out var dict)) return;

            var data = Encoding.UTF8.GetBytes(message);
            var seg = new ArraySegment<byte>(data);

            foreach (var kv in dict)
            {
                var ws = kv.Value;
                if (ws == null) continue;
                if (ws.State != WebSocketState.Open)
                {
                    dict.TryRemove(kv.Key, out var _);
                    continue;
                }

                try
                {
                    await ws.SendAsync(seg, WebSocketMessageType.Text, true, ct);
                }
                catch
                {
                    try { ws.CloseAsync(WebSocketCloseStatus.InternalServerError, "error", CancellationToken.None).Wait(200); } catch { }
                    dict.TryRemove(kv.Key, out var _);
                }
            }
        }

        public void Dispose()
        {
            foreach (var kv in _channels)
            {
                foreach (var socketKv in kv.Value)
                {
                    try { socketKv.Value.CloseAsync(WebSocketCloseStatus.NormalClosure, "shutdown", CancellationToken.None).Wait(500); } catch { }
                }
            }
            _channels.Clear();
        }
    }
}
