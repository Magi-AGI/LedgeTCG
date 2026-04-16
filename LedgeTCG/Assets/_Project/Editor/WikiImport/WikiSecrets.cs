using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    internal sealed class WikiSecrets
    {
        [JsonProperty("baseUrl")] public string BaseUrl = "https://wiki.magi-agi.org/api/mcp";
        [JsonProperty("username")] public string Username;
        [JsonProperty("password")] public string Password;
        [JsonProperty("role")] public string Role = "user";

        public const string FileName = "wiki.secret.json";

        public static string ExpectedPath =>
            Path.Combine(
                Application.dataPath,
                "_Project", "Scripts", "Editor", "WikiImport", FileName);

        public static WikiSecrets TryLoad(out string error)
        {
            var path = ExpectedPath;
            if (!File.Exists(path))
            {
                error = $"Missing {FileName} at {path}. " +
                        $"Copy wiki.secret.json.example to wiki.secret.json and fill in creds.";
                return null;
            }

            try
            {
                var json = File.ReadAllText(path);
                var secrets = JsonConvert.DeserializeObject<WikiSecrets>(json);
                if (secrets == null ||
                    string.IsNullOrEmpty(secrets.Username) ||
                    string.IsNullOrEmpty(secrets.Password))
                {
                    error = $"{FileName} is missing username or password.";
                    return null;
                }
                error = null;
                return secrets;
            }
            catch (JsonException ex)
            {
                error = $"{FileName} is not valid JSON: {ex.Message}";
                return null;
            }
        }
    }
}
