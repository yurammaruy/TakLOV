using System;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface.Windowing;

namespace TakLOV;

public sealed class MainWindow : Window
{
    private static readonly (string Label, string Command)[] SendChannels =
    [
        ("Canal atual", ""), ("Say", "/s"), ("Party", "/p"), ("Free Company", "/fc"), ("Alliance", "/a"),
        ("Yell", "/y"), ("Shout", "/sh"), ("Novice Network", "/n"),
        ("Linkshell 1", "/l1"), ("Linkshell 2", "/l2"), ("Linkshell 3", "/l3"), ("Linkshell 4", "/l4"),
        ("Linkshell 5", "/l5"), ("Linkshell 6", "/l6"), ("Linkshell 7", "/l7"), ("Linkshell 8", "/l8"),
        ("CWLS 1", "/cwl1"), ("CWLS 2", "/cwl2"), ("CWLS 3", "/cwl3"), ("CWLS 4", "/cwl4"),
        ("CWLS 5", "/cwl5"), ("CWLS 6", "/cwl6"), ("CWLS 7", "/cwl7"), ("CWLS 8", "/cwl8"),
        ("Tell (sussurro)", "/tell"),
    ];

    private static readonly (string Label, XivChatType[] Types)[] ReadChannels =
    [
        ("Say", [XivChatType.Say]), ("Shout", [XivChatType.Shout]), ("Yell", [XivChatType.Yell]),
        ("Party", [XivChatType.Party, XivChatType.CrossParty]), ("Alliance", [XivChatType.Alliance]),
        ("Tell recebido", [XivChatType.TellIncoming]), ("Free Company", [XivChatType.FreeCompany]),
        ("Novice Network", [XivChatType.NoviceNetwork]),
        ("Linkshells", [XivChatType.Ls1, XivChatType.Ls2, XivChatType.Ls3, XivChatType.Ls4,
                        XivChatType.Ls5, XivChatType.Ls6, XivChatType.Ls7, XivChatType.Ls8]),
        ("Cross-world Linkshells", [XivChatType.CrossLinkShell1, XivChatType.CrossLinkShell2,
                        XivChatType.CrossLinkShell3, XivChatType.CrossLinkShell4, XivChatType.CrossLinkShell5,
                        XivChatType.CrossLinkShell6, XivChatType.CrossLinkShell7, XivChatType.CrossLinkShell8]),
        ("Falas de NPC", [XivChatType.NPCDialogue, XivChatType.NPCDialogueAnnouncements]),
    ];

    private readonly Plugin plugin;
    private string portuguese = string.Empty;
    private string english = string.Empty;
    private string status = string.Empty;
    private bool busy;
    private string newPlayer = string.Empty;
    private string playerStatus = string.Empty;
    private int request;

    public MainWindow(Plugin plugin) : base("Tak&LOV###TakLOV")
    {
        this.plugin = plugin;
        Size = new Vector2(480, 380);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => plugin.Config;

    public void SetText(string text)
    {
        IsOpen = true;
        portuguese = text;
        Translate();
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("tabs"))
            return;

        if (ImGui.BeginTabItem("Escrever"))
        {
            DrawWrite();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Jogadores"))
        {
            DrawPlayers();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Configurações"))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawWrite()
    {
        var channel = Math.Clamp(Config.SendChannel, 0, SendChannels.Length - 1);
        if (ImGui.BeginCombo("Canal", SendChannels[channel].Label))
        {
            for (var i = 0; i < SendChannels.Length; i++)
            {
                if (ImGui.Selectable(SendChannels[i].Label, i == channel))
                {
                    Config.SendChannel = i;
                    plugin.Save();
                }
            }

            ImGui.EndCombo();
        }

        if (SendChannels[channel].Command == "/tell")
        {
            var target = Config.TellTarget;
            if (ImGui.InputText("Nome Sobrenome@Mundo", ref target, 64))
            {
                Config.TellTarget = target;
                plugin.Save();
            }
        }

        ImGui.Text($"Sua mensagem ({Languages.Label(Config.TextSource)}, Enter traduz):");
        ImGui.SetNextItemWidth(-1);
        var before = portuguese;
        ImGui.InputText("##pt", ref portuguese, 500);
        var enter = ImGui.IsItemDeactivated()
            && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));
        if (before != portuguese)
        {
            // Texto mudou: descarta a tradução antiga para não enviar coisa errada.
            english = string.Empty;
            status = string.Empty;
            request++;
            busy = false;
        }

        ImGui.BeginDisabled(busy || string.IsNullOrWhiteSpace(portuguese));
        if (ImGui.Button("Traduzir") || (enter && !busy))
            Translate();
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.Text($"Revise antes de enviar ({Languages.Label(Config.TextTarget)}):");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##en", ref english, 500);

        ImGui.BeginDisabled(busy || string.IsNullOrWhiteSpace(english));
        if (ImGui.Button("Enviar"))
            Send(SendChannels[channel].Command);
        ImGui.SameLine();
        if (ImGui.Button("Copiar"))
            ImGui.SetClipboardText(english);
        ImGui.EndDisabled();

        if (busy)
            ImGui.Text("Traduzindo...");
        else if (status.Length > 0)
            ImGui.TextWrapped(status);
    }

    private void Translate()
    {
        var text = portuguese.Trim();
        if (text.Length == 0)
            return;

        var id = ++request;
        busy = true;
        english = string.Empty;
        status = string.Empty;

        _ = Task.Run(async () =>
        {
            string result = string.Empty, error = string.Empty;
            try
            {
                result = await plugin.Translator.TranslateAsync(text, Config.TextSource, Config.TextTarget);
            }
            catch (Exception e)
            {
                error = e.Message;
            }

            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (id != request)
                    return; // o usuário já mudou o texto
                english = result;
                status = error;
                busy = false;
            });
        });
    }

    private void Send(string command)
    {
        var message = GameChat.Clean(english);

        // Impede que o texto traduzido seja executado como comando do jogo.
        if (message.StartsWith('/'))
        {
            status = "A mensagem não pode começar com \"/\".";
            return;
        }

        if (command == "/tell")
        {
            var target = Config.TellTarget.Trim();
            if (target.Length == 0 || !target.Contains('@'))
            {
                status = "Informe o destinatário como Nome Sobrenome@Mundo.";
                return;
            }

            command = $"/tell {target}";
        }

        var line = command.Length == 0 ? message : $"{command} {message}";
        if (Encoding.UTF8.GetByteCount(line) > GameChat.MaxBytes)
        {
            status = "Mensagem longa demais. Encurte antes de enviar.";
            return;
        }

        // Limpa antes de enviar para um clique duplo não mandar duas vezes.
        var sent = english;
        english = string.Empty;
        _ = Plugin.Framework.RunOnFrameworkThread(() =>
        {
            try
            {
                GameChat.Send(line);
                portuguese = string.Empty;
                status = "Enviado.";
            }
            catch (Exception e)
            {
                english = sent;
                status = e.Message;
            }
        });
    }

    private void DrawPlayers()
    {
        var only = Config.OnlyMarked;
        if (ImGui.Checkbox("Traduzir somente os jogadores marcados", ref only))
        {
            Config.OnlyMarked = only;
            plugin.Save();
        }

        if (ImGui.Button("Abrir chat dos marcados"))
            plugin.OpenMarkedWindow();

        var inGame = Config.PrintInGameChat;
        if (ImGui.Checkbox("Mostrar a tradução também no chat do jogo", ref inGame))
        {
            Config.PrintInGameChat = inGame;
            plugin.Save();
        }

        if (ImGui.Button("Marcar jogador selecionado"))
            playerStatus = plugin.MarkTarget() ? string.Empty : "Selecione um jogador no jogo primeiro.";

        ImGui.InputText("Nome Sobrenome@Mundo", ref newPlayer, 64);
        if (ImGui.Button("Marcar pelo nome"))
        {
            var pieces = newPlayer.Split('@', 2);
            if (pieces[0].Trim().Length == 0)
            {
                playerStatus = "Digite o nome do jogador.";
            }
            else
            {
                plugin.Mark(pieces[0], pieces.Length > 1 ? pieces[1] : string.Empty);
                newPlayer = string.Empty;
                playerStatus = string.Empty;
            }
        }

        if (playerStatus.Length > 0)
            ImGui.TextWrapped(playerStatus);

        ImGui.Separator();
        if (Config.Marked.Count == 0)
        {
            ImGui.TextWrapped(Config.OnlyMarked
                ? "Ninguém marcado: nada será traduzido."
                : "Ninguém marcado.");
            return;
        }

        ImGui.Text("Marcados:");
        for (var i = 0; i < Config.Marked.Count; i++)
        {
            var player = Config.Marked[i];
            var remove = ImGui.Button($"Remover##{i}");
            ImGui.SameLine();
            ImGui.Text(player.ToString());
            if (!remove)
                continue;

            Config.Marked.RemoveAt(i);
            plugin.Save();
            break;
        }
    }

    private void DrawSettings()
    {
        var provider = (int)Config.Provider;
        ImGui.Text("Tipo da chave:");
        var changed = ImGui.RadioButton("Gemini (AI Studio)", ref provider, (int)Provider.Gemini);
        ImGui.SameLine();
        changed |= ImGui.RadioButton("Cloud Translation", ref provider, (int)Provider.CloudTranslation);
        if (changed)
        {
            Config.Provider = (Provider)provider;
            plugin.Save();
        }

        var key = Config.ApiKey;
        if (ImGui.InputText("Chave API", ref key, 256, ImGuiInputTextFlags.Password))
        {
            Config.ApiKey = key;
            plugin.Save();
        }

        if (Config.Provider == Provider.Gemini)
        {
            var model = Config.GeminiModel;
            if (ImGui.InputText("Modelo", ref model, 80))
            {
                Config.GeminiModel = model;
                plugin.Save();
            }
        }

        ImGui.Separator();
        ImGui.Text("Idiomas (original > traduzir):");
        LanguagePair("Chat", Config.ChatSource, Config.ChatTarget,
            code => Config.ChatSource = code, code => Config.ChatTarget = code);
        LanguagePair("Texto", Config.TextSource, Config.TextTarget,
            code => Config.TextSource = code, code => Config.TextTarget = code);

        ImGui.Separator();
        var showButton = Config.ShowChatButton;
        if (ImGui.Checkbox("Botão \"Traduzir\" ao lado da barra de chat", ref showButton))
        {
            Config.ShowChatButton = showButton;
            plugin.Save();
        }

        var offset = new Vector2(Config.ButtonOffsetX, Config.ButtonOffsetY);
        if (ImGui.DragFloat2("Ajustar posição (X, Y)", ref offset, 1f))
        {
            Config.ButtonOffsetX = offset.X;
            Config.ButtonOffsetY = offset.Y;
            plugin.Save();
        }

        ImGui.Separator();
        var translate = Config.TranslateChat;
        if (ImGui.Checkbox("Traduzir o chat recebido", ref translate))
        {
            Config.TranslateChat = translate;
            plugin.Save();
        }

        var own = Config.TranslateOwnMessages;
        if (ImGui.Checkbox("Traduzir também as minhas mensagens", ref own))
        {
            Config.TranslateOwnMessages = own;
            plugin.Save();
        }

        ImGui.Separator();
        ImGui.Text("Canais traduzidos:");
        var channels = Config.Channels!;
        foreach (var (label, types) in ReadChannels)
        {
            var on = types.All(channels.Contains);
            if (!ImGui.Checkbox(label, ref on))
                continue;

            foreach (var type in types)
            {
                if (on)
                    channels.Add(type);
                else
                    channels.Remove(type);
            }

            plugin.Save();
        }
    }

    private void LanguagePair(string label, string source, string target,
        Action<string> setSource, Action<string> setTarget)
    {
        ImGui.Text($"{label}:");
        ImGui.SameLine(70 * ImGui.GetIO().FontGlobalScale);
        LanguageCombo($"##{label}source", source, true, setSource);
        ImGui.SameLine();
        ImGui.Text(">");
        ImGui.SameLine();
        LanguageCombo($"##{label}target", target, false, setTarget);
    }

    private void LanguageCombo(string id, string current, bool allowAuto, Action<string> set)
    {
        ImGui.SetNextItemWidth(130 * ImGui.GetIO().FontGlobalScale);
        if (!ImGui.BeginCombo(id, Languages.Label(current)))
            return;

        foreach (var language in Languages.All)
        {
            if (!allowAuto && language.Code == Languages.Auto)
                continue;
            if (ImGui.Selectable(language.Label, language.Code == current))
            {
                set(language.Code);
                plugin.Save();

                // A tradução pronta na aba Escrever já não vale para o novo idioma.
                english = string.Empty;
                request++;
                busy = false;
            }
        }

        ImGui.EndCombo();
    }

    public static System.Collections.Generic.HashSet<XivChatType> DefaultChannels() =>
        ReadChannels.Where(c => c.Label != "Falas de NPC").SelectMany(c => c.Types).ToHashSet();
}
