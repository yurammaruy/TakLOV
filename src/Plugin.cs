using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using System.Threading.Tasks;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace TakLOV;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;

    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;

    public Configuration Config { get; }
    public Translator Translator { get; }

    private readonly WindowSystem windows = new("TakLOV");
    private readonly MainWindow window;
    private readonly ChatBarButton chatButton;
    private readonly MarkedWindow markedWindow;
    private DateTime lastError = DateTime.MinValue;
    private volatile bool disposed;
    private int pending;

    // Fila do /tls e /tlsp: as mensagens saem na ordem em que foram digitadas.
    private Task sendQueue = Task.CompletedTask;

    public Plugin()
    {
        Config = Interface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Channels ??= MainWindow.DefaultChannels();
        Translator = new Translator(Config);
        window = new MainWindow(this);
        windows.AddWindow(window);
        chatButton = new ChatBarButton(this);
        markedWindow = new MarkedWindow(this);
        windows.AddWindow(markedWindow);
        Commands.AddHandler("/tlc", new CommandInfo((_, _) => markedWindow.Toggle())
        {
            HelpMessage = "Abre ou fecha o chat dos jogadores marcados.",
        });

        Commands.AddHandler("/taklov", new CommandInfo((_, _) => window.Toggle())
        {
            HelpMessage = "Abre a janela do Tak&LOV.",
        });
        Commands.AddHandler("/tll", new CommandInfo(OnTranslateCommand)
        {
            HelpMessage = "/tll <texto> traduz na janela, para revisar antes de enviar.",
        });

        Commands.AddHandler("/tls", new CommandInfo(OnTranslateAndSend)
        {
            HelpMessage = "/tls <texto> traduz e envia na hora no canal atual, sem revisão.",
        });
        Commands.AddHandler("/tlsp", new CommandInfo(OnTranslateAndSend)
        {
            HelpMessage = "/tlsp <texto> traduz e envia na hora na Party, sem revisão.",
        });

        Chat.ChatMessage += OnChatMessage;
        ContextMenu.OnMenuOpened += OnMenuOpened;
        Interface.UiBuilder.Draw += windows.Draw;
        Interface.UiBuilder.Draw += chatButton.Draw;
        Interface.UiBuilder.OpenConfigUi += Open;
        Interface.UiBuilder.OpenMainUi += Open;
    }

    public void Save() => Interface.SavePluginConfig(Config);

    private void Open() => window.IsOpen = true;

    public void OpenMarkedWindow() => markedWindow.IsOpen = true;

    private void OnTranslateCommand(string command, string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            window.Toggle();
        else
            window.SetText(args.Trim());
    }

    private void OnTranslateAndSend(string command, string args)
    {
        var original = args.Trim();
        var prefix = ChatBarButton.ChatCommand.Match(original).Value;
        var text = original[prefix.Length..].Trim();

        if (command == "/tlsp")
        {
            // O canal já é a Party: outro comando no texto seria um engano.
            if (original.StartsWith('/'))
            {
                Chat.PrintError("O /tlsp já envia na Party. Escreva só a mensagem.", "Tak&LOV");
                return;
            }

            prefix = "/p ";
        }

        if (original.StartsWith('/') && prefix.Length == 0)
        {
            Chat.PrintError("Comando de chat não reconhecido. Nada foi enviado.", "Tak&LOV");
            return;
        }

        if (text.Length == 0)
        {
            Chat.PrintError($"Use: {command} <texto>", "Tak&LOV");
            return;
        }

        sendQueue = TranslateAndSendAsync(sendQueue, prefix, text, Config.TextSource, Config.TextTarget);
    }

    private async Task TranslateAndSendAsync(Task previous, string prefix, string text, string source, string target)
    {
        await previous.ConfigureAwait(false);
        try
        {
            var translated = GameChat.Clean(await Translator.TranslateAsync(text, source, target).ConfigureAwait(false));
            await Framework.RunOnFrameworkThread(() =>
            {
                if (disposed)
                    return;
                if (translated.Length == 0 || translated.StartsWith('/'))
                    throw new InvalidOperationException("Tradução inválida.");
                GameChat.Send(prefix + translated);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (disposed)
        {
        }
        catch (Exception e)
        {
            Log.Warning(e.Message);
            if (!disposed)
            {
                await Framework.RunOnFrameworkThread(
                    () => Chat.PrintError($"Não enviado: \"{text}\". {e.Message}", "Tak&LOV")).ConfigureAwait(false);
            }
        }
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (!Config.Channels!.Contains(message.LogKind))
            return;

        var (name, world) = SenderOf(message);
        var marked = IsMarked(name, world);
        if (Config.OnlyMarked ? !marked
            : !Config.TranslateOwnMessages && message.SourceKind == XivChatRelationKind.LocalPlayer && !marked)
            return;

        // Sem janela nem chat do jogo para mostrar, não gasta a cota traduzindo.
        if (!marked && !Config.PrintInGameChat)
            return;

        // Copia o texto agora: o objeto da mensagem não deve ser usado depois do evento.
        var text = message.Message.TextValue.Trim();
        if (text.Length == 0)
            return;
        var sender = message.Sender.TextValue;
        var channel = ChannelName(message.LogKind);

        // A linha entra na janela já na ordem de chegada; o texto é preenchido depois.
        var line = marked ? markedWindow.Add(channel, name.Length > 0 ? name : sender) : null;

        var canTranslate = Config.TranslateChat && !string.IsNullOrWhiteSpace(Config.ApiKey)
            && text.Length >= 2 && text.Any(char.IsLetter);

        // O limite evita acumular pedidos em cidades muito movimentadas.
        if (!canTranslate || pending >= 20)
        {
            if (line != null)
                line.Text = text;
            return;
        }

        System.Threading.Interlocked.Increment(ref pending);

        _ = Task.Run(async () =>
        {
            try
            {
                var translated = await Translator.TranslateAsync(text, Config.ChatSource, Config.ChatTarget);
                if (line != null)
                    line.Text = translated;

                if (!disposed && Config.PrintInGameChat
                    && !string.Equals(translated, text, StringComparison.OrdinalIgnoreCase))
                {
                    var who = sender.Length > 0 ? $"{sender}: " : string.Empty;
                    await Framework.RunOnFrameworkThread(
                        () => Chat.Print($"[{channel}] {who}{translated}", "Tak&LOV"));
                }
            }
            catch (OperationCanceledException) when (disposed)
            {
            }
            catch (Exception e)
            {
                if (line != null)
                    line.Text = $"{text} (sem tradução)";
                Log.Warning(e.Message);
                if (!disposed && DateTime.UtcNow - lastError > TimeSpan.FromMinutes(1))
                {
                    lastError = DateTime.UtcNow;
                    await Framework.RunOnFrameworkThread(() => Chat.PrintError(e.Message, "Tak&LOV"));
                }
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref pending);
            }
        });
    }

    public bool IsMarked(string name, string world) => Config.Marked.Any(m => m.Matches(name, world));

    public void Mark(string name, string world)
    {
        name = name.Trim();
        world = world.Trim();
        if (name.Length == 0 || IsMarked(name, world))
            return;
        Config.Marked.Add(new MarkedPlayer { Name = name, World = world });
        Save();
        Chat.Print($"{name} marcado: as falas serão traduzidas.", "Tak&LOV");
    }

    public void Unmark(string name, string world)
    {
        if (Config.Marked.RemoveAll(m => m.Matches(name, world)) == 0)
            return;
        Save();
        Chat.Print($"{name} desmarcado.", "Tak&LOV");
    }

    /// Marca o jogador selecionado (alvo) no jogo. Devolve false se o alvo não for um jogador.
    public bool MarkTarget()
    {
        if (Targets.Target is not IPlayerCharacter player)
            return false;
        Mark(player.Name.TextValue, player.HomeWorld.ValueNullable?.Name.ExtractText() ?? string.Empty);
        return true;
    }

    // Opção no menu do botão direito (no personagem, no nome no chat, na party, etc.).
    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.Target is not MenuTargetDefault target || string.IsNullOrEmpty(target.TargetName))
            return;

        // Só jogadores têm mundo de origem válido; NPCs e objetos não.
        var world = target.TargetHomeWorld.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrEmpty(world) || target.TargetHomeWorld.RowId is 0 or 65535)
            return;

        var name = target.TargetName;
        var marked = IsMarked(name, world);
        args.AddMenuItem(new MenuItem
        {
            Name = marked ? "Desmarcar tradução" : "Marcar para tradução",
            PrefixChar = 'T',
            OnClicked = _ =>
            {
                if (marked)
                    Unmark(name, world);
                else
                    Mark(name, world);
            },
        });
    }

    private static (string Name, string World) SenderOf(IHandleableChatMessage message)
    {
        var player = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (player != null)
            return (player.PlayerName, player.World.ValueNullable?.Name.ExtractText() ?? string.Empty);

        // Sem link de jogador: remove números de party e ícones antes do nome.
        var text = message.Sender.TextValue;
        var start = 0;
        while (start < text.Length && !char.IsLetter(text[start]))
            start++;
        return (text[start..].Trim(), string.Empty);
    }

    private static string ChannelName(XivChatType type)
    {
        var name = type.ToString();
        if (name.StartsWith("CrossLinkShell"))
            return "CWLS" + name["CrossLinkShell".Length..];
        return type switch
        {
            XivChatType.TellIncoming => "Tell",
            XivChatType.CrossParty => "Party",
            XivChatType.FreeCompany => "FC",
            XivChatType.NPCDialogue or XivChatType.NPCDialogueAnnouncements => "NPC",
            _ => name,
        };
    }

    public void Dispose()
    {
        disposed = true;
        Chat.ChatMessage -= OnChatMessage;
        ContextMenu.OnMenuOpened -= OnMenuOpened;
        Interface.UiBuilder.Draw -= windows.Draw;
        Interface.UiBuilder.Draw -= chatButton.Draw;
        Interface.UiBuilder.OpenConfigUi -= Open;
        Interface.UiBuilder.OpenMainUi -= Open;
        Commands.RemoveHandler("/taklov");
        Commands.RemoveHandler("/tll");
        Commands.RemoveHandler("/tlc");
        Commands.RemoveHandler("/tls");
        Commands.RemoveHandler("/tlsp");
        windows.RemoveAllWindows();
        Translator.Dispose();
    }
}
