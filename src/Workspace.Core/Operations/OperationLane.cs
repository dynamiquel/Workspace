namespace Workspace.Core.Operations;

/// <summary>Read: up to 4 at once (queries). Write: 1 (mutations). Background: 1 (long operations).</summary>
public enum OperationLane { Read, Write, Background }
