namespace Rune.Controls;

internal sealed class RecoveryException(string path, Exception cause)
    : IOException($"Could not replace the original. Your edits are in {path}", cause)
{
    public string RecoveryPath { get; } = path;
}
