using System;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace TakLOV;

internal static class GameChat
{
    public const int MaxBytes = 500;

    /// Troca pontuação tipográfica, que o jogo pode recusar, por ASCII.
    public static string Clean(string text) => text.ReplaceLineEndings(" ")
        .Replace('\u2018', '\'').Replace('\u2019', '\'')
        .Replace('\u201C', '"').Replace('\u201D', '"')
        .Replace('\u2013', '-').Replace('\u2014', '-')
        .Replace("\u2026", "...")
        .Trim();

    /// Envia como se o jogador tivesse digitado. Deve rodar na thread do jogo.
    public static unsafe void Send(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) > MaxBytes)
            throw new InvalidOperationException("Mensagem longa demais para o chat do jogo.");

        var text = Utf8String.FromString(line);
        try
        {
            // Remove caracteres que o teclado do jogo não permitiria.
            text->SanitizeString(
                AllowedEntities.Numbers | AllowedEntities.UppercaseLetters | AllowedEntities.LowercaseLetters |
                AllowedEntities.SpecialCharacters | AllowedEntities.OtherCharacters | AllowedEntities.CJK,
                null);
            if (text->ToString() != line)
                throw new InvalidOperationException("A mensagem tem caracteres que o jogo não aceita (ex.: emoji).");

            UIModule.Instance()->ProcessChatBoxEntry(text, nint.Zero, false);
        }
        finally
        {
            text->Dtor(true);
        }
    }
}
