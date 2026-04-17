using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    internal sealed class WikiApiClient : IDisposable
    {
        private readonly HttpClient http;
        private readonly string baseUrl;
        private string token;

        public WikiApiClient(string baseUrl)
        {
            this.baseUrl = baseUrl.TrimEnd('/');
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LedgeTCG-WikiImporter/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }

        public async Task AuthenticateAsync(string username, string password, string role, CancellationToken ct)
        {
            var body = JsonConvert.SerializeObject(new AuthRequest
            {
                Username = username,
                Password = password,
                Role = role,
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/auth")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            using var res = await http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Auth failed ({(int)res.StatusCode}) POST {baseUrl}/auth: {text}");
            var parsed = JsonConvert.DeserializeObject<AuthResponse>(text);
            if (parsed == null || string.IsNullOrEmpty(parsed.Token))
                throw new InvalidOperationException($"Auth response missing token: {text}");
            token = parsed.Token;
        }

        public async Task<List<CardSummary>> ListByTypeAsync(string type, CancellationToken ct, int pageSize = 100)
        {
            RequireToken();
            var all = new List<CardSummary>();
            int offset = 0;
            while (true)
            {
                var url = $"{baseUrl}/cards?type={Uri.EscapeDataString(type)}&limit={pageSize}&offset={offset}";
                using var req = Authorized(HttpMethod.Get, url);
                using var res = await http.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode)
                    throw new InvalidOperationException(
                        $"List {type} failed ({(int)res.StatusCode}): {text}");
                var page = JsonConvert.DeserializeObject<CardListResponse>(text);
                if (page?.Cards != null) all.AddRange(page.Cards);
                if (page?.NextOffset == null) break;
                offset = page.NextOffset.Value;
            }
            return all;
        }

        public Task<CardDetail> GetCardAsync(string name, CancellationToken ct) =>
            GetCardAsync(name, rendered: false, ct);

        /// When rendered is true, requests fully-resolved content with all
        /// wiki includes expanded — required for baking because the card
        /// template's {{+field|content}} placeholders are replaced with the
        /// actual per-card values (cost, rarity, tones, etc.) inside
        /// .card-slot wrappers.
        public async Task<CardDetail> GetCardAsync(string name, bool rendered, CancellationToken ct)
        {
            RequireToken();
            var url = $"{baseUrl}/cards/{Uri.EscapeDataString(name)}";
            if (rendered) url += "?rendered=true";
            using var req = Authorized(HttpMethod.Get, url);
            using var res = await http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Get '{name}' failed ({(int)res.StatusCode}): {text}");
            return JsonConvert.DeserializeObject<CardDetail>(text);
        }

        private HttpRequestMessage Authorized(HttpMethod method, string url)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return req;
        }

        private void RequireToken()
        {
            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException("Not authenticated; call AuthenticateAsync first.");
        }

        public void Dispose() => http.Dispose();
    }
}
