using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace TakLOV;

internal sealed class ChatLine
{
    public string Header { get; init; } = string.Empty;

    // null enquanto a tradução não chega.
    public volatile string? Text;
}

/// Conversa somente dos jogadores marcados, já no idioma escolhido.
internal sealed class MarkedWindow : Window
{
    private const int MaxLines = 200;
    private readonly Plugin plugin;
    private readonly List<ChatLine> lines = new();
    private bool scrollDown;

    public MarkedWindow(Plugin plugin) : base("Tak&LOV - Marcados###TakLOVMarked")
    {
        this.plugin = plugin;
        Size = new Vector2(460, 260);
        SizeCondition = ImGuiCond.FirstUseEver;
        IsOpen = plugin.Config.ShowMarkedWindow;
        RespectCloseHotkey = false; // Esc no jogo não fecha a janela
    }

    public ChatLine Add(string channel, string sender)
    {
        var line = new ChatLine { Header = $"{DateTime.Now:HH:mm} [{channel}] {sender}: " };
        lock (lines)
        {
            lines.Add(line);
            if (lines.Count > MaxLines)
                lines.RemoveAt(0);
        }

        scrollDown = true;
        return line;
    }

    public override void OnOpen() => Remember(true);

    public override void OnClose() => Remember(false);

    private void Remember(bool open)
    {
        if (plugin.Config.ShowMarkedWindow == open)
            return;
        plugin.Config.ShowMarkedWindow = open;
        plugin.Save();
    }

    public override void Draw()
    {
        if (ImGui.Button("Limpar"))
        {
            lock (lines)
                lines.Clear();
        }

        ImGui.SameLine();
        ImGui.Text($"Idioma: {Languages.Label(plugin.Config.ChatTarget)}  |  Marcados: {plugin.Config.Marked.Count}");
        ImGui.Separator();

        if (ImGui.BeginChild("lines"))
        {
            // Só rola sozinho se você já estava no fim da conversa.
            var atBottom = ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4;
            ImGui.PushTextWrapPos(0);
            lock (lines)
            {
                if (lines.Count == 0)
                    ImGui.TextUnformatted("As falas dos jogadores marcados aparecem aqui.");
                foreach (var line in lines)
                    ImGui.TextUnformatted(line.Header + (line.Text ?? "..."));
            }

            ImGui.PopTextWrapPos();
            if (scrollDown && atBottom)
                ImGui.SetScrollHereY(1);
            scrollDown = false;
        }

        ImGui.EndChild();
    }
}
