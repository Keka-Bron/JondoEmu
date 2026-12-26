using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;

namespace DofusQoL.Client.Core
{
    internal sealed class QoLApiClient
    {
        private const string BaseUrl = "http://127.0.0.1:8888/api/dofus-qol/";
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        private readonly ConcurrentQueue<Action> _toUnity = new ConcurrentQueue<Action>();
        private readonly string _token;

        public bool HasToken => _token.Length > 0;

        public QoLApiClient(string token)
        {
            _token = (token ?? "").Trim();
        }

        public void DrainUnityQueue()
        {
            while (_toUnity.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception ex) { MelonLogger.Warning($"[DofusQoL] UI dispatch error: {ex.Message}"); }
            }
        }

        public void EnqueueUnity(Action action)
        {
            if (action != null)
                _toUnity.Enqueue(action);
        }

        public async Task<(int Code, JsonElement? Body)> PostAsync(string route, Dictionary<string, object> payload = null)
        {
            if (!HasToken) return (401, null);

            var body = payload ?? new Dictionary<string, object>();
            body["token"] = _token;
            if (!body.ContainsKey("lang"))
                body["lang"] = LocalizationService.ActiveLanguage ?? "en";

            try
            {
                using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(BaseUrl + route, content);
                string text = await response.Content.ReadAsStringAsync();
                JsonElement? parsed = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(text))
                        parsed = JsonDocument.Parse(text).RootElement.Clone();
                }
                catch { }
                return ((int)response.StatusCode, parsed);
            }
            catch
            {
                return (0, null);
            }
        }
    }
}
