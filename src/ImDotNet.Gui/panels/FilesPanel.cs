using ImGuiNET;
using ImDotNet.Core.Logging;
using System.Numerics;
using Serilog;

namespace ImDotNet.Gui.Panels;

public sealed class FilesPanelState
{
    public bool AutoScroll = true;
    public string? CurrentFolder = null;
    public List<string> VideoFiles = new();
    public int SelectedIndex = -1;
    public event Action<string>? FileSelected;
    public void SelectFile(string path) => FileSelected?.Invoke(path);
}

public sealed class FilesPanel
{
    private readonly FilesPanelState _state;
    private readonly ILogger _log;
    private bool _showFolderDialog = false;
    private string _folderPath = "";
    private string _invalidPathMessage = "";

    private string _currentBrowsePath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private string[] _currentDirEntries = [];
    private bool _browserVisible = false;

    private static readonly string[] VIDEO_EXTENSIONS =
    {
        ".mp4", ".mkv", ".avi", ".mov", ".flv", ".wmv", ".webm",
        ".m4v", ".mpg", ".mpeg", ".3gp", ".ogv", ".ts", ".m2ts"
    };

    public FilesPanel(FilesPanelState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _log = Logger.Get(typeof(FilesPanel));
    }

    public void Draw()
    {
        var viewport = ImGui.GetMainViewport();
        var workPos = viewport.WorkPos;
        var workSize = viewport.WorkSize;

        var panelWidth = workSize.X * 0.25f;
        var panelHeight = workSize.Y;

        var flags = ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoDocking
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoTitleBar;

        ImGui.SetNextWindowPos(workPos);
        ImGui.SetNextWindowSize(new Vector2(panelWidth, panelHeight));
        ImGui.SetNextWindowViewport(viewport.ID);

        ImGui.Begin("Files##panel", flags);

        if (ImGui.Button("Open Folder", new Vector2(-1, 0)))
        {
            _showFolderDialog = true;
        }

        ImGui.Separator();

        if (_state.CurrentFolder != null)
        {
            ImGui.TextWrapped($"Folder: {_state.CurrentFolder}");
        }

        ImGui.BeginChild("##files_list", new Vector2(0, 0), ImGuiChildFlags.Borders);

        if (_state.VideoFiles.Count == 0)
        {
            ImGui.TextDisabled("No video files found");
        }
        else
        {
            ImGui.Text($"Videos ({_state.VideoFiles.Count})");
            ImGui.Separator();

            for (int i = 0; i < _state.VideoFiles.Count; i++)
            {
                var file = _state.VideoFiles[i];
                var fileName = Path.GetFileName(file);

                ImGui.PushID(i);

                bool isSelected = _state.SelectedIndex == i;
                if (ImGui.Selectable(fileName, isSelected))
                {
                    _state.SelectedIndex = i;
                    _log.Information("Selected video: {File}", file);
                    _state.SelectFile(file);
                }

                ImGui.PopID();

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(file);
            }
        }

        ImGui.EndChild();
        ImGui.End();

        DrawFolderDialog();
    }

    private void DrawFolderDialog()
    {
        if (_showFolderDialog)
        {
            ImGui.OpenPopup("Select Folder");
            _showFolderDialog = false;
            _invalidPathMessage = "";
            _browserVisible = false;
        }

        var center = ImGui.GetMainViewport().GetCenter();
        ImGui.SetNextWindowPos(center, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(520, 0), ImGuiCond.Always);

        bool open = true;
        if (!ImGui.BeginPopupModal("Select Folder", ref open, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings))
            return;

        ImGui.Text("Folder Path:");
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 80);
        if (ImGui.InputText("##folderpath", ref _folderPath, 1024, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            if (Directory.Exists(_folderPath))
            {
                _currentBrowsePath = _folderPath;
                RefreshDirEntries(_currentBrowsePath);
            }
        }

        ImGui.SameLine();
        if (ImGui.Button(_browserVisible ? "Hide" : "Browse", new Vector2(-1, 0)))
        {
            _browserVisible = !_browserVisible;
            if (_browserVisible)
            {
                _currentBrowsePath = Directory.Exists(_folderPath)
                    ? _folderPath
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                RefreshDirEntries(_currentBrowsePath);
            }
        }

        if (_browserVisible)
        {
            ImGui.Spacing();

            if (ImGui.Button("^ Up##browser"))
            {
                var parent = Directory.GetParent(_currentBrowsePath)?.FullName;
                if (parent != null)
                {
                    _currentBrowsePath = parent;
                    _folderPath = _currentBrowsePath;
                    RefreshDirEntries(_currentBrowsePath);
                }
            }

            ImGui.SameLine();
            ImGui.TextDisabled(_currentBrowsePath);

            ImGui.BeginChild("##folder_browser", new Vector2(-1, 200), ImGuiChildFlags.Borders);

            foreach (var entry in _currentDirEntries)
            {
                var name = Path.GetFileName(entry);
                if (string.IsNullOrEmpty(name)) name = entry;

                if (ImGui.Selectable($"  {name}###{entry}", _currentBrowsePath == entry,
                    ImGuiSelectableFlags.AllowDoubleClick))
                {
                    _currentBrowsePath = entry;
                    _folderPath = entry;

                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        RefreshDirEntries(_currentBrowsePath);
                    }
                }
            }

            ImGui.EndChild();
        }

        ImGui.Spacing();

        ImGui.Text("Quick Access:");
        ImGui.Columns(2, "##quickaccess", false);

        if (ImGui.Button("Home", new Vector2(-1, 0)))
            SetBrowsePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        ImGui.NextColumn();

        if (ImGui.Button("Desktop", new Vector2(-1, 0)))
            SetBrowsePath(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        ImGui.NextColumn();

        if (ImGui.Button("Downloads", new Vector2(-1, 0)))
            SetBrowsePath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        ImGui.NextColumn();

        if (ImGui.Button("Documents", new Vector2(-1, 0)))
            SetBrowsePath(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

        ImGui.Columns(1);
        ImGui.Spacing();

        if (!string.IsNullOrEmpty(_invalidPathMessage))
        {
            ImGui.TextColored(new Vector4(1, 0.3f, 0.3f, 1), _invalidPathMessage);
            ImGui.Spacing();
        }

        ImGui.Separator();

        float buttonWidth = 120;
        float spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (buttonWidth * 2 + spacing));

        if (ImGui.Button("Load", new Vector2(buttonWidth, 0)))
        {
            if (Directory.Exists(_folderPath))
            {
                LoadVideosFromFolder(_folderPath);
                ImGui.CloseCurrentPopup();
            }
            else
            {
                _invalidPathMessage = "Path does not exist or is not accessible.";
            }
        }

        ImGui.SameLine();

        if (ImGui.Button("Cancel", new Vector2(buttonWidth, 0)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void SetBrowsePath(string path)
    {
        _currentBrowsePath = path;
        _folderPath = path;
        if (_browserVisible)
            RefreshDirEntries(path);
    }

    private void RefreshDirEntries(string path)
    {
        try
        {
            _currentDirEntries = Directory.GetDirectories(path)
                .OrderBy(d => Path.GetFileName(d))
                .ToArray();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not read directory: {Path}", path);
            _currentDirEntries = [];
        }
    }

    private void LoadVideosFromFolder(string folderPath)
    {
        try
        {
            _state.CurrentFolder = folderPath;
            _state.VideoFiles.Clear();
            _state.SelectedIndex = -1;

            var files = Directory.GetFiles(folderPath, "*.*", SearchOption.AllDirectories)
                .Where(f => VIDEO_EXTENSIONS.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => Path.GetFileName(f))
                .ToList();

            _state.VideoFiles.AddRange(files);
            _log.Information("Loaded {Count} video files from {Folder}", files.Count, folderPath);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error loading videos from folder: {Folder}", folderPath);
        }
    }
}
