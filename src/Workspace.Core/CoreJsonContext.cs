using System.Text.Json.Serialization;
using Workspace.Core.Models;
using Workspace.Core.Settings;

namespace Workspace.Core;

/// <summary>Source-generated JSON metadata for everything Core persists. Add a type here when you persist it.</summary>
[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(P4Options))]
[JsonSerializable(typeof(ConnectionsState))]
[JsonSerializable(typeof(UiState))]
[JsonSerializable(typeof(UiOptions))]
[JsonSerializable(typeof(PickerState))]
[JsonSerializable(typeof(ChangelistFiles))]
[JsonSerializable(typeof(ChangelistSummary))]
[JsonSerializable(typeof(ClientInfo))]
[JsonSerializable(typeof(DepotEntry))]
[JsonSerializable(typeof(FileRevision))]
[JsonSerializable(typeof(FileState))]
[JsonSerializable(typeof(PendingChangelist))]
[JsonSerializable(typeof(ReconcileEntry))]
[JsonSerializable(typeof(ServerInfo))]
[JsonSerializable(typeof(ShelvedFile))]
[JsonSerializable(typeof(StreamInfo))]
[JsonSerializable(typeof(SubmittedChangelist))]
[JsonSerializable(typeof(SubmittedFile))]
[JsonSerializable(typeof(SyncProgress))]
[JsonSerializable(typeof(SyncRecord))]
[JsonSerializable(typeof(IReadOnlyList<ChangelistSummary>))]
[JsonSerializable(typeof(IReadOnlyList<ClientInfo>))]
[JsonSerializable(typeof(IReadOnlyList<DepotEntry>))]
[JsonSerializable(typeof(IReadOnlyList<FileRevision>))]
[JsonSerializable(typeof(IReadOnlyList<FileState>))]
[JsonSerializable(typeof(IReadOnlyList<PendingChangelist>))]
[JsonSerializable(typeof(IReadOnlyList<StreamInfo>))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
