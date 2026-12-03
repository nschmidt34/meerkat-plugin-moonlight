namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>What putting a picture into the tab needs of this computer.</summary>
/// <param name="Windows">The X server; null where Meerkat does not run on one. Asked once, when first needed.</param>
/// <param name="Processes">Tells which process a window belongs to.</param>
public sealed record StreamEmbedding(Lazy<IWindowServer?> Windows, IProcessTree Processes)
{
    public static StreamEmbedding OfThisComputer() => new(new Lazy<IWindowServer?>(XcbWindowServer.TryConnect), new ProcessTree());
}
