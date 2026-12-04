namespace Workspace.Core.Services;

public sealed record MergeInputs(string DepotPath, string LocalPath, byte[] Base, byte[] Theirs, byte[] Yours, string TheirsSpec, string BaseSpec);
