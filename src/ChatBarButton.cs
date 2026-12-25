using System;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace TakLOV;

/// Botão ao lado da barra de chat: troca o texto digitado pela tradução, sem enviar.
internal sealed class ChatBarButton
{
    // Comando de chat no começo da linha, que não deve ser traduzido.
    internal static readonly Regex ChatCommand = new(
        @"^/(?:(?:tell|t)\s+(?:<\w+>|\S+\s+[^\s@]+@\S+)|say|s|party|p|fc|freecompany|alliance|a|yell|y|shout|sh|" +
        @"novice|beginner|n|reply|r|linkshell[1-8]|l[1-8]|cwlinkshell[1-8]|cwl[1-8]|pvpteam|pt|em|emote)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Plugin plugin;
    private string status = string.Empty;
    private DateTime statusUntil;
    private bool busy;

    public ChatBarButton(Plugin plugin) => this.plugin = plugin;

    public unsafe void Draw()
    {
        if (!plugin.Config.ShowChatButton)
            return;

        var input = FindInput(out var scale);
        if (input == null || input->OwnerNode == null)
            return;

        var node = &input->OwnerNode->AtkResNode;
        var position = ImGui.GetMainViewport().Pos
            + new Vector2(node->ScreenX + node->Width * scale + 6, node->ScreenY)
            + new Vector2(plugin.Config.ButtonOffsetX, plugin.Config.ButtonOffsetY);
        ImGui.SetNextWindowPos(position);

        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        if (ImGui.Begin("###TakLOVChatButton", flags))
        {
            if (ImGui.Button(busy ? "..." : "Traduzir") && !busy)
                Translate(input->RawString.ToString());

            if (DateTime.UtcNow < statusUntil)
                ImGui.Text(status);
        }

        ImGui.End();
    }

    private static unsafe AtkComponentTextInput* FindInput(out float scale)
    {
        scale = 1;
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ChatLog").Address;
        if (addon == null || !addon->IsVisible)
            return null;

        scale = addon->Scale;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)node)->Component;
            if (component != null && component->GetComponentType() == ComponentType.TextInput)
                return (AtkComponentTextInput*)component;
        }

        return null;
    }

    private void Show(string message)
    {
        status = message;
        statusUntil = DateTime.UtcNow.AddSeconds(6);
    }

    private void Translate(string original)
    {
        if (string.IsNullOrWhiteSpace(original))
        {
            Show("Escreva algo no chat primeiro.");
            return;
        }

        // Links de item e auto-translate seriam perdidos na troca.
        foreach (var c in original)
        {
            if (char.IsControl(c))
            {
                Show("Remova links ou auto-translate antes de traduzir.");
                return;
            }
        }

        var prefix = ChatCommand.Match(original).Value;
        if (original.StartsWith('/') && prefix.Length == 0)
        {
            Show("Esse comando não pode ser traduzido.");
            return;
        }

        var message = original[prefix.Length..].Trim();
        if (message.Length == 0)
            return;

        busy = true;
        _ = Task.Run(async () =>
        {
            string result = string.Empty, error = string.Empty;
            try
            {
                result = await plugin.Translator.TranslateAsync(
                    message, plugin.Config.TextSource, plugin.Config.TextTarget);
            }
            catch (Exception e)
            {
                error = e.Message;
            }

            await Plugin.Framework.RunOnFrameworkThread(() => Apply(original, prefix, result, error));
        });
    }

    private unsafe void Apply(string original, string prefix, string result, string error)
    {
        busy = false;
        if (error.Length > 0)
        {
            Show(error);
            return;
        }

        var input = FindInput(out _);
        if (input == null || input->RawString.ToString() != original)
        {
            Show("O texto mudou. Clique de novo.");
            return;
        }

        var translated = GameChat.Clean(result);
        if (prefix.Length == 0 && translated.StartsWith('/'))
        {
            Show("A tradução começou com \"/\" e foi descartada.");
            return;
        }

        var line = prefix + translated;
        if (Encoding.UTF8.GetByteCount(line) > GameChat.MaxBytes)
        {
            Show("Tradução longa demais. Encurte o texto.");
            return;
        }

        input->SetText(line);
        Show("Revise e aperte Enter.");
    }
}
