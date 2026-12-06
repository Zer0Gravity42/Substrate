using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel;

/// <summary>
/// Reads the scan panel with the reader for the ship's HUD: the Gatac Hyun draws its panel in another font (Outfit,
/// where the Argo uses Blender Pro), so it has its own templates and reader. <paramref name="gatacHud"/> is asked on
/// every read (the ship can change between reads); it must be cheap and never throw.
/// </summary>
public sealed class ShipPanelReader(Func<bool> gatacHud, IPanelReader argo, IPanelReader gatac) : IPanelReader
{
    public PanelReading? Read(Frame f) => (gatacHud() ? gatac : argo).Read(f);
}
