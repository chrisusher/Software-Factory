using System.Text.Json.Serialization;
using Shared.Enums;

namespace Shared.Repos;

public sealed class Repo
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    [JsonConverter(typeof(JsonStringEnumConverter<RepoProvider>))]
    public RepoProvider Provider
    {
        get; set;
    }
}
