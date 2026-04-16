using System.Collections.Generic;
using Newtonsoft.Json;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    internal sealed class AuthRequest
    {
        [JsonProperty("username")] public string Username;
        [JsonProperty("password")] public string Password;
        [JsonProperty("role")] public string Role;
    }

    internal sealed class AuthResponse
    {
        [JsonProperty("token")] public string Token;
        [JsonProperty("expires_in")] public int ExpiresIn;
    }

    internal sealed class CardSummary
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("id")] public int Id;
        [JsonProperty("type")] public string Type;
        [JsonProperty("updated_at")] public string UpdatedAt;
    }

    internal sealed class CardListResponse
    {
        [JsonProperty("cards")] public List<CardSummary> Cards = new();
        [JsonProperty("total")] public int Total;
        [JsonProperty("limit")] public int Limit;
        [JsonProperty("offset")] public int Offset;
        [JsonProperty("next_offset")] public int? NextOffset;
    }

    internal sealed class CardDetail
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("id")] public int Id;
        [JsonProperty("type")] public string Type;
        [JsonProperty("content")] public string Content;
        [JsonProperty("updated_at")] public string UpdatedAt;
    }
}
