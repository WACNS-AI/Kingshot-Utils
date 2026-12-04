using QRCoder;

namespace Kingshot_Utils.Features.Events;

/// <summary>QR codes of share links, drawn on the server as SVG (QRCoder, MIT), so no script is needed.</summary>
public static class QrCodes
{
    public static string Svg(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(6);
    }
}
