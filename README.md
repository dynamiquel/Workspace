# Workspace
[![CI](https://github.com/dynamiquel/Workspace/actions/workflows/ci.yml/badge.svg)](https://github.com/dynamiquel/Workspace/actions/workflows/ci.yml)

A fast, lightweight desktop client for Perforce (Helix Core), built with .NET and Avalonia. It runs on
Windows, Linux and macOS and covers the everyday loop: browse, check out, diff, resolve, shelve, submit
and sync, with an editor-grade diff and merge view.

![Diff editor](docs/images/diff.png)

## Highlights

- **Quick to open and light to keep open.** It aims for under a second to a usable window and under
  150 MB of RAM at idle. Trees are virtualized and load lazily, so a folder with 100k children expands
  in a blink.
- **A real diff editor.** The working side is editable, with per-change revert, inline word highlights,
  an overview ruler, ignore-whitespace and syntax highlighting.
- **A 3-way merge editor.** It handles conflicts with auto resolve, accept theirs/yours, and hand edits
  in the result.
- **Careful with the server.** Every p4 command passes through one app-wide gate that caps concurrency
  and the start rate, so the client stays a good citizen on a busy server.
- **Extensible.** Add your own tools to menus, replace Submit with your own workflow, and turn
  changelist tags into clickable badges. Your P4V custom tools show up too.

![Merge editor](docs/images/merge.png)

## Features

### Browse
- **Depot** and **Workspace** trees with file status icons, context menus, a path box and
  reveal-in-tree.
- **History** for folders and files, paged as you scroll.
- **File view** with revision history and a syntax-highlighted code viewer.

### Changelists
- **Pending** panel that refreshes itself. Drag files between changelists, and see badges from your
  extensions.
- **Pending changelist** document with *Opened* and *Shelved* tabs. Each opened file shows whether it
  matches its shelved copy, differs from it, or isn't shelved.
- **Submitted** panel and changelist document, plus **Find changelist** (Ctrl+G).
- Shelve, unshelve, revert, move, edit descriptions, and submit with a file picker.

### Diff and merge
- Side-by-side diff editor with next/previous change, revert a single change, and save edits back to
  the working file.
- 3-way merge editor for resolving conflicts.
- Hand any diff or merge to your own external tool instead.

### Sync and streams
- **Get Latest** with progress and cancel, a prompt for writable files, and a record of the last full
  sync.
- Switch streams, workspaces and connections from the top bar.

### Connections
- Login with password or SSO, SSL fingerprint trust, and a login retry when a ticket expires.
- **P4 Code Review** (Swarm): open the review for a changelist or create one.

### Quality of life
- Log panel with every p4 command run, an operations popup for long-running work, and toasts.
- Dark, light and system themes; configurable code font.
- Window layout, panel sizes and open state are remembered between sessions.

## Requirements

- The [p4 command-line client](https://www.perforce.com/downloads/helix-command-line-client-p4) on
  `PATH` (or set `P4Path` in settings).
- To build: the [.NET 11 SDK](https://dotnet.microsoft.com/download).

## Build and run

```sh
dotnet run --project src/Workspace.Desktop
```

### Publish

`publish.sh` and `publish.ps1` produce a self-contained, single-file build in `artifacts/<rid>/`. No
.NET install is needed to run it.

```sh
./publish.sh linux-x64      # or win-x64, osx-arm64
```

```powershell
./publish.ps1 win-x64
```

## Configuration

Settings are edited in the app (Ctrl+,) and stored in `settings.json` in the app data folder:
`%APPDATA%\Workspace` on Windows and `~/.config/Workspace` elsewhere. Set `WORKSPACE_DATA_ROOT` to use
another folder. The same folder holds the cache, logs and extensions.

| Setting | Default | Notes |
| --- | --- | --- |
| `P4:P4Path` | `p4` | Path to the p4 client. |
| `P4:EditorCommand` | `code -g "{file}:{line}"` | Opens files in your editor. |
| `P4:DiffToolCommand` | | External diff tool. Placeholders: `{left}` `{right}`. |
| `P4:MergeToolCommand` | | External merge tool. Placeholders: `{base}` `{theirs}` `{yours}` `{merged}`. |
| `P4:PendingRefreshSeconds` | `30` | Pending refresh interval while focused (minimum 10). |
| `P4:UnfocusedRefreshSeconds` | `300` | Refresh interval while in the background (minimum 60). |
| `P4:SyncParallelThreads` | `0` | Parallel sync threads, 0 to 8. |
| `P4:MaxConcurrentCommands` | `6` | Most p4 commands running at once. |
| `P4:MaxCommandsPerSecond` | `20` | Steady p4 command start rate. |
| `P4:CodeFontFamily`, `P4:CodeFontSize` | `13` | Font for code and diffs. |
| `Ui:Theme` | `Dark` | `Dark`, `Light` or `System`. |

## Extensions

An extension is a folder in the `extensions` folder (Tools > Open extensions folder) with an
`extension.json`. Reload with Tools > Reload extensions. Comments are allowed.

```jsonc
{
  "id": "acme.tools",
  "name": "Acme tools",
  "when": { "port": "ssl:perforce.acme.com:1666" },  // optional: only for this server or user
  "tools": [
    {
      "id": "lint",
      "label": "Lint changelist",
      "menuPath": "Acme",                  // optional submenu
      "exe": "acme-lint",
      "args": "--change {cl} --client {client}",
      "contexts": ["changelist"],          // global, changelist, file, folder
      "refreshOnExit": ["pending"],        // pending, submitted, files, have
      "showOutput": true
    }
  ],
  "overrides": { "changelist.submit": "lint" },  // replace a built-in action
  "badges": [
    {
      "pattern": "(?i)\\[jira:([A-Z]+-[0-9]+)\\]",
      "name": "$1",
      "color": "#95b1cc",
      "url": "https://jira.example.com/browse/$1"
    }
  ]
}
```

Argument placeholders: `{cl}` `{port}` `{user}` `{client}` `{stream}` `{root}` `{depotPaths}`
`{localPaths}` `{depotPath}` `{localPath}` `{localDir}`. Use `{{` and `}}` for literal braces.

Your P4V custom tools (`~/.p4qt/customtools.xml`) are picked up automatically and appear alongside
extension tools. Working samples are in [`examples/`](examples).

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| F1 | Keyboard shortcuts |
| Ctrl+, | Settings |
| F5 | Refresh |
| Ctrl+Shift+E / W | Depot / Workspace |
| Ctrl+Shift+G / H | Pending / Submitted |
| Ctrl+G | Find changelist |
| Ctrl+W | Close tab |
| Ctrl+` | Log panel |
| F7 / Shift+F7 | Next / previous change (diff) |
| Alt+F5 | Revert change (diff) |
| Ctrl+S | Save (diff) |
| Ctrl+F | Find |
| Shift+F10 | Context menu |

## Development

| Project | Contents |
| --- | --- |
| `src/Workspace.Core` | p4 command runner, parsing, services, cache, settings, extensions |
| `src/Workspace.ViewModels` | UI-independent view models (CommunityToolkit.Mvvm) |
| `src/Workspace.UI` | Avalonia views, controls, diff and merge editors |
| `src/Workspace.Desktop` | App entry point and host setup |
| `tests/` | Unit, view model, headless UI and integration tests |
| `tools/` | Fixture capture and a large-depot seeder for performance testing |

```sh
dotnet build Workspace.slnx
dotnet test --solution Workspace.slnx
```

Integration tests run against a throwaway local `p4d`. They are skipped unless `p4d` and `p4` are on
`PATH`, or `WORKSPACE_P4D` and `WORKSPACE_P4` point at them. Release builds also check timing budgets.

## License

[MIT](LICENSE).

Built on [Avalonia](https://avaloniaui.net), [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit),
[Semi.Avalonia](https://github.com/irihitech/Semi.Avalonia),
[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet),
[DiffPlex](https://github.com/mmanela/diffplex), [TextMateSharp](https://github.com/danipen/TextMateSharp),
Microsoft.Data.Sqlite and Microsoft.Extensions. Bundled fonts and icons: Google Sans and JetBrains Mono
(SIL OFL 1.1) and [Codicons](https://github.com/microsoft/vscode-codicons) (CC BY 4.0). Full notices
are in the app's About dialog.
