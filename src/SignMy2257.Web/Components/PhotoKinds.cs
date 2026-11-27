using SignMy2257.Core;

namespace SignMy2257.Web.Components;

public static class PhotoKinds
{
    public static readonly IReadOnlyList<(ImageKind Kind, string Label)> All =
    [
        (ImageKind.IdFront, "Front of your ID"),
        (ImageKind.IdBack, "Back of your ID (not needed for a passport)"),
        (ImageKind.Face, "Your face together with the front of your ID"),
    ];
}
