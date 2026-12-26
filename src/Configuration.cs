using System.Collections.Generic;
using Dalamud.Configuration;
using Dalamud.Game.Text;

namespace TakLOV;

public enum Provider { Gemini, CloudTranslation }

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public string ApiKey { get; set; } = string.Empty;
    public Provider Provider { get; set; } = Provider.Gemini;
    public string GeminiModel { get; set; } = "gemini-3.5-flash-lite";
    public bool TranslateChat { get; set; } = true;
    public bool TranslateOwnMessages { get; set; }
    public bool OnlyMarked { get; set; } = true;
    public List<MarkedPlayer> Marked { get; set; } = new();
    // Idiomas: chat recebido e texto que você escreve.
    public string ChatSource { get; set; } = "auto";
    public string ChatTarget { get; set; } = "pt";
    public string TextSource { get; set; } = "pt";
    public string TextTarget { get; set; } = "en";

    public bool ShowChatButton { get; set; } = true;
    public float ButtonOffsetX { get; set; }
    public float ButtonOffsetY { get; set; }
    public bool ShowMarkedWindow { get; set; } = true;
    public bool PrintInGameChat { get; set; }
    public int SendChannel { get; set; }
    public string TellTarget { get; set; } = string.Empty;

    // null = ainda não configurado (o desserializador somaria os padrões aos canais salvos)
    public HashSet<XivChatType>? Channels { get; set; }
}

public sealed class MarkedPlayer
{
    public string Name { get; set; } = string.Empty;

    // Vazio = vale para qualquer mundo.
    public string World { get; set; } = string.Empty;

    public override string ToString() => World.Length == 0 ? Name : $"{Name}@{World}";

    public bool Matches(string name, string world) =>
        string.Equals(Name, name, System.StringComparison.OrdinalIgnoreCase)
        && (World.Length == 0 || world.Length == 0
            || string.Equals(World, world, System.StringComparison.OrdinalIgnoreCase));
}
