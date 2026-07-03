using ImGuiNET;
using ImDotNet.Core.Audio;
using ImDotNet.Core.Logging;
using System.Numerics;
using Serilog;

namespace ImDotNet.Gui.Panels;

public sealed class AudioAnalyzerPanelState
{
    public string? SelectedFile = null;
    public AnalyzerResult? Result = null;
    public bool IsLoading = false;
    public string? ErrorMessage = null;
}

public sealed class AudioAnalyzerPanel : IDisposable
{
    private readonly AudioAnalyzerPanelState _state;
    private readonly Analyzer _analyzer;
    private readonly ILogger _log;
    private CancellationTokenSource? _cts;

    public AudioAnalyzerPanel(AudioAnalyzerPanelState state)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _analyzer = new Analyzer();
        _log = Logger.Get(typeof(AudioAnalyzerPanel));
    }

    public async Task LoadFileAsync(string filePath)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();

        _state.SelectedFile = filePath;
        _state.IsLoading = true;
        _state.ErrorMessage = null;
        _state.Result = null;

        try
        {
            _state.Result = await _analyzer.AnalyzeAsync(filePath, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            _log.Debug("Analysis cancelled for {File}", filePath);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to analyze {File}", filePath);
            _state.ErrorMessage = ex.Message;
        }
        finally
        {
            _state.IsLoading = false;
        }
    }

    public void Draw(Vector2 pos, Vector2 size)
    {
        var flags = ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoDocking
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoTitleBar;

        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.Begin("##audio_analyzer", flags);

        ImGui.Text("Audio Analyzer");
        ImGui.SameLine();
        ImGui.TextDisabled(_state.SelectedFile != null
            ? Path.GetFileName(_state.SelectedFile)
            : "— no file selected");
        ImGui.Separator();

        if (_state.SelectedFile == null)
        {
            CenteredText("Select a video from the file browser");
            ImGui.End();
            return;
        }

        if (_state.IsLoading)
        {
            CenteredText("Analyzing audio...");
            ImGui.End();
            return;
        }

        if (_state.ErrorMessage != null)
        {
            ImGui.TextColored(new Vector4(1, 0.3f, 0.3f, 1), $"Error: {_state.ErrorMessage}");
            ImGui.End();
            return;
        }

        var result = _state.Result;
        if (result == null)
        {
            CenteredText("No data");
            ImGui.End();
            return;
        }

        var avail = ImGui.GetContentRegionAvail();
        // Reserve space: stats row ~100px, two plots share the rest
        float statsHeight = 90f;
        float plotHeight = (avail.Y - statsHeight - 80f) / 2f;
        float plotWidth = avail.X;

        // ── Waveform ──────────────────────────────────────────────
        DrawSectionHeader("Waveform");
        DrawWaveformWithLegend(result.Waveform, plotWidth, plotHeight);
        ImGui.Spacing();

        // ── FFT Spectrum ──────────────────────────────────────────
        DrawSectionHeader("FFT Spectrum");
        DrawFftWithLegend(result.Fft, plotWidth, plotHeight, result.FftBinWidth);
        ImGui.Spacing();

        // ── Stats summary ─────────────────────────────────────────
        DrawSectionHeader("Summary");
        DrawStats(result);

        ImGui.End();
    }

    private static void DrawWaveformWithLegend(float[] data, float width, float height)
    {
        if (data.Length == 0)
        {
            DrawPlaceholder(width, height);
            return;
        }

        float maxAbs = data.Max(v => Math.Abs(v));
        if (maxAbs == 0) maxAbs = 1f;
        float scale = 1f / maxAbs; // autoscale to fill ±1

        // Scale copy so ImGui fills the plot nicely
        var scaled = data.Select(v => v * scale).ToArray();

        var cursorBefore = ImGui.GetCursorScreenPos();
        ImGui.PlotLines("##waveform", ref scaled[0], scaled.Length, 0, null, -1f, 1f, new Vector2(width, height));
        var plotMin = cursorBefore;
        var plotMax = new Vector2(cursorBefore.X + width, cursorBefore.Y + height);

        var dl = ImGui.GetWindowDrawList();
        uint dimWhite = ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, 0.35f));
        uint textCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.8f, 0.8f, 0.8f, 0.9f));

        // Zero line label
        float midY = (plotMin.Y + plotMax.Y) / 2f;
        dl.AddText(new Vector2(plotMin.X + 4, midY - 7), dimWhite, "0.0");

        // +peak / -peak labels  
        dl.AddText(new Vector2(plotMin.X + 4, plotMin.Y + 2), textCol, $"+{maxAbs:F3}");
        dl.AddText(new Vector2(plotMin.X + 4, plotMax.Y - 14), textCol, $"-{maxAbs:F3}");

        // Sample count
        string info = $"{data.Length} samples";
        var infoSize = ImGui.CalcTextSize(info);
        dl.AddText(new Vector2(plotMax.X - infoSize.X - 6, plotMin.Y + 2), dimWhite, info);
    }

    private static void DrawFftWithLegend(float[] data, float width, float height, float binWidth)
    {
        if (data.Length == 0)
        {
            DrawPlaceholder(width, height);
            return;
        }

        float maxVal = data.Max();
        if (maxVal == 0) maxVal = 1f;

        var cursorBefore = ImGui.GetCursorScreenPos();
        ImGui.PlotHistogram("##fft", ref data[0], data.Length, 0, null, 0f, maxVal, new Vector2(width, height));
        var plotMin = cursorBefore;
        var plotMax = new Vector2(cursorBefore.X + width, cursorBefore.Y + height);

        var dl = ImGui.GetWindowDrawList();
        uint textCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.8f, 0.8f, 0.8f, 0.9f));
        uint dimCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, 0.35f));

        // Frequency axis ticks: 0, Nyquist/4, Nyquist/2
        float nyquist = binWidth * data.Length;
        string[] freqLabels = ["0 Hz", $"{nyquist / 4 / 1000f:F1} kHz", $"{nyquist / 2 / 1000f:F1} kHz"];
        float[] freqX = [plotMin.X + 4, plotMin.X + width / 2f - 20, plotMax.X - 50];
        for (int i = 0; i < freqLabels.Length; i++)
            dl.AddText(new Vector2(freqX[i], plotMax.Y - 14), dimCol, freqLabels[i]);

        // Dominant freq
        int domBin = Array.IndexOf(data, maxVal);
        float domHz = domBin * binWidth;
        string domLabel = domHz >= 1000
            ? $"peak {domHz / 1000f:F2} kHz"
            : $"peak {domHz:F0} Hz";
        var labelSize = ImGui.CalcTextSize(domLabel);
        dl.AddText(new Vector2(plotMax.X - labelSize.X - 6, plotMin.Y + 2), textCol, domLabel);

        // Amplitude scale
        dl.AddText(new Vector2(plotMin.X + 4, plotMin.Y + 2), dimCol, "1.0");
        dl.AddText(new Vector2(plotMin.X + 4, plotMax.Y - 28), dimCol, "0.0");
    }

    private static void DrawStats(AnalyzerResult r)
    {
        float peakDb = r.PeakAmplitude > 0 ? 20f * MathF.Log10(r.PeakAmplitude) : float.NegativeInfinity;
        float rmsDb = r.RmsAmplitude > 0 ? 20f * MathF.Log10(r.RmsAmplitude) : float.NegativeInfinity;
        float crestDb = peakDb - rmsDb; // crest factor
        float domKhz = r.DominantFrequencyHz / 1000f;

        var ts = TimeSpan.FromSeconds(r.DurationSeconds);
        string duration = $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";

        // Color-code peak: green < -6dB, yellow < -1dB, red otherwise
        Vector4 peakColor = peakDb < -6f
            ? new Vector4(0.3f, 1f, 0.3f, 1f)
            : peakDb < -1f
                ? new Vector4(1f, 0.85f, 0.2f, 1f)
                : new Vector4(1f, 0.3f, 0.3f, 1f);

        float col = ImGui.GetContentRegionAvail().X / 4f;

        ImGui.Columns(4, "##stats", false);
        ImGui.SetColumnWidth(0, col);
        ImGui.SetColumnWidth(1, col);
        ImGui.SetColumnWidth(2, col);
        ImGui.SetColumnWidth(3, col);

        // Col 0 – format
        ImGui.TextDisabled("Duration"); ImGui.Text(duration);
        ImGui.TextDisabled("Sample rate"); ImGui.Text($"{r.SampleRate / 1000f:F1} kHz");
        ImGui.TextDisabled("Channels"); ImGui.Text(r.Channels == 1 ? "Mono" : r.Channels == 2 ? "Stereo" : $"{r.Channels}ch");

        ImGui.NextColumn();

        // Col 1 – levels
        ImGui.TextDisabled("Peak");
        ImGui.TextColored(peakColor, $"{peakDb:F2} dBFS");
        ImGui.TextDisabled("RMS"); ImGui.Text($"{rmsDb:F2} dBFS");
        ImGui.TextDisabled("Crest"); ImGui.Text($"{crestDb:F2} dB");

        ImGui.NextColumn();

        // Col 2 – frequency
        ImGui.TextDisabled("Dominant freq");
        ImGui.Text(domKhz >= 1f ? $"{domKhz:F2} kHz" : $"{r.DominantFrequencyHz:F0} Hz");
        ImGui.TextDisabled("FFT bin width"); ImGui.Text($"{r.FftBinWidth:F1} Hz");
        ImGui.TextDisabled("FFT bins"); ImGui.Text($"{r.Fft.Length}");

        ImGui.NextColumn();

        // Col 3 – diagnostics
        ImGui.TextDisabled("Dynamic range");
        float dr = -rmsDb; // rough estimate
        ImGui.Text($"~{dr:F1} dB");
        ImGui.TextDisabled("Clipping risk");
        var clipColor = peakDb > -1f ? new Vector4(1, 0.3f, 0.3f, 1) : new Vector4(0.3f, 1, 0.3f, 1);
        ImGui.TextColored(clipColor, peakDb > -1f ? "YES" : "No");
        ImGui.TextDisabled("Waveform pts"); ImGui.Text($"{r.Waveform.Length}");

        ImGui.Columns(1);
    }

    private static void DrawPlaceholder(float width, float height)
    {
        ImGui.Dummy(new Vector2(width, height));
        var dl = ImGui.GetWindowDrawList();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        dl.AddRect(min, max, ImGui.GetColorU32(ImGuiCol.Border));
        var center = (min + max) / 2;
        dl.AddText(center - new Vector2(30, 8), ImGui.GetColorU32(ImGuiCol.TextDisabled), "No data");
    }

    private static void DrawSectionHeader(string label)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Text(label);
        var endPos = ImGui.GetCursorScreenPos();
        dl.AddLine(
            new Vector2(pos.X, endPos.Y - 1),
            new Vector2(pos.X + ImGui.GetContentRegionAvail().X, endPos.Y - 1),
            ImGui.GetColorU32(ImGuiCol.Separator));
    }

    private static void CenteredText(string text)
    {
        var avail = ImGui.GetContentRegionAvail();
        var textSize = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos((avail - textSize) / 2);
        ImGui.TextDisabled(text);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _analyzer.Dispose();
    }
}
