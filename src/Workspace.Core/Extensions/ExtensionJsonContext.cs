using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workspace.Core.Extensions;

/// <summary>Hand-written manifests: camelCase, comments and trailing commas allowed.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ExtensionManifest))]
internal sealed partial class ExtensionJsonContext : JsonSerializerContext;
