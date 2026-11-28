namespace SignMy2257.Core;

/// <summary>
/// The statements a performer accepts (REQ-PERF-8). These are drafts that a lawyer has not reviewed.
/// Change the version whenever the wording changes: each record keeps the text that was accepted.
/// </summary>
public static class Statements
{
    public const string Version = "draft-2026-11-27";

    public static IReadOnlyList<string> DataHandling(int originalImageDays, int retentionDays) =>
    [
        "The information and images I submit, including my date of birth, home address, identity document details, "
            + "pictures of my identity document and of my face, and my signature, are collected to make and keep the "
            + "age verification record that producers keep under 18 U.S.C. § 2257 and 28 C.F.R. Part 75.",
        "I consent to this service storing them, and to the companies named on this record, and any co-producer added "
            + "to this production later, viewing and downloading them. Each producer is responsible for how it keeps "
            + "and uses what it downloads.",
        $"The service deletes the separate image files {originalImageDays} days after I submit, and deletes the record "
            + $"{retentionDays} days after the production was last updated. Producers may keep downloaded copies longer, "
            + "including for as long as the law requires.",
        "I can ask the producers named on this record about my information, including to see, correct, or delete it. "
            + "Legal record keeping duties may prevent deletion.",
    ];

    public static IReadOnlyList<string> Attestation { get; } =
    [
        "I am at least 18 years old today, and I was at least 18 years old on the date of original production shown on "
            + "this record.",
        "The identity document in my images is my own, is genuine and unaltered, and had not expired on the date of "
            + "original production.",
        "The images show me and that document. Any adjustments I made only cropped, straightened, or changed the "
            + "brightness and contrast of the pictures.",
        "I have listed every name I have used, including birth, maiden, and married names, aliases, nicknames, and "
            + "stage and professional names.",
        "All other information I entered is true and complete.",
        "I understand that giving false information or documents may be a crime.",
    ];
}
