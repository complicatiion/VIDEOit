namespace VIDEOit.App.Services;

/// <summary>
/// Safe mode (<c>--safe</c> or Shift held at start): software output, no hardware decoding, no animations, no extra decoders.
/// For broken graphics drivers – the settings themselves are not changed.
/// </summary>
public static class SafeMode
{
    public static bool IsOn { get; private set; }

    public static void Enable() => IsOn = true;
}
