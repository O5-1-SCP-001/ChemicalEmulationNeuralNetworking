using System;
using System.Collections.Concurrent;
using System.Threading;

namespace CHEMICALEMULATION.Server
{
    internal sealed class RateLimiter
    {
        private readonly ConcurrentDictionary<string, (int Count, DateTime WindowStart)> _counts = new();
        private readonly TimeSpan _window = TimeSpan.FromMinutes(1);
        private readonly int _limit;

        public RateLimiter(int limitPerMinute = 30)
        {
            _limit = limitPerMinute;
        }

        public bool TryRequest(string key)
        {
            var now = DateTime.UtcNow;
            _counts.AddOrUpdate(key, (1, now), (k, old) =>
            {
                if (now - old.WindowStart > _window) return (1, now);
                return (old.Count + 1, old.WindowStart);
            });

            var val = _counts[key];
            return val.Count <= _limit;
        }
    }
}
