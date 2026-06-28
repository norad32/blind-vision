using ImGuiNET;

namespace ImDotNet.Gui.Panels;

public sealed class MainPanel
{
    public void Draw()
    {
        ImGui.Text("BlindVision - Audio/Vision based Blind Analyzer");
        ImGui.Separator();
        ImGui.Spacing();
    }
}
