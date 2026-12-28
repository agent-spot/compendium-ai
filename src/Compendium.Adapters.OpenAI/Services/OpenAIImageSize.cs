// -----------------------------------------------------------------------
// <copyright file="OpenAIImageSize.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace Compendium.Adapters.OpenAI.Services;

/// <summary>
/// The <c>size</c> OpenAI is asked for, from the aspect ratio and the resolution of a request.
/// </summary>
/// <remarks>
/// <para>
/// OpenAI takes <c>WIDTHxHEIGHT</c> with both edges multiples of 16 and at most 3840, a ratio between 1:3 and 3:1, and
/// 655,360 to 8,294,400 pixels in total. A resolution is a number of pixels to come near:
/// <see cref="ImageResolution.Standard"/> 1024 × 1024, <see cref="ImageResolution.High"/> 2048 × 2048, and
/// <see cref="ImageResolution.UltraHigh"/> the most the limits allow for the ratio.
/// </para>
/// <para>
/// Among the sizes within 15% of that number, the one whose ratio is the closest wins, then the closest number of pixels:
/// 16:9 is 1280x720, exact, rather than 1360x768. At Standard, 3:2 and 2:3 are the documented 1536x1024 and 1024x1536.
/// </para>
/// </remarks>
internal static class OpenAIImageSize
{
    /// <summary>The model chooses the shape from the prompt.</summary>
    public const string Auto = "auto";

    internal const int Step = 16;
    internal const int MaxEdge = 3840;
    internal const int MaxRatio = 3;
    internal const int MinPixels = 655_360;
    internal const int MaxPixels = 8_294_400;

    private const double Tolerance = 0.15;

    /// <summary>
    /// The size for a request, or <c>AI.InvalidRequest</c> when the ratio is malformed or outside 1:3 to 3:1.
    /// </summary>
    /// <remarks>
    /// Without a ratio, the shape is the model's choice (<see cref="Auto"/>) only when no resolution is asked and the default
    /// one is Standard: <c>auto</c> takes no resolution, and OpenAI does not document the one it picks. Any resolution asked,
    /// or a higher default, is honoured with a square, since it decides the price.
    /// </remarks>
    public static Result<string> For(string? aspectRatio, ImageResolution? asked, ImageResolution byDefault)
    {
        var resolution = asked ?? byDefault;
        if (!Enum.IsDefined(resolution))
        {
            return Invalid($"The resolution is unknown: {(int)resolution}.");
        }

        if (aspectRatio is null)
        {
            return asked is null && resolution == ImageResolution.Standard
                ? Result.Success(Auto)
                : Result.Success(Format(Closest(1, 1, resolution)));
        }

        if (!TryParse(aspectRatio, out var width, out var height))
        {
            return Invalid("The aspect ratio must be 'width:height' with two positive whole numbers, such as '16:9'.");
        }

        if (width > (long)height * MaxRatio || height > (long)width * MaxRatio)
        {
            return Invalid($"OpenAI makes images between 1:3 and 3:1, not {width}:{height}.");
        }

        return Result.Success(Format(Closest(width, height, resolution)));
    }

    private static Result<string> Invalid(string reason) => Result.Failure<string>(AIErrors.InvalidRequest(reason));

    private static bool TryParse(string aspectRatio, out int width, out int height)
    {
        height = 0;
        var parts = aspectRatio.Split(':');
        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out width)
            && parts.Length == 2
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out height)
            && width > 0
            && height > 0;
    }

    private static (int Width, int Height) Closest(int ratioWidth, int ratioHeight, ImageResolution resolution)
    {
        if (resolution == ImageResolution.Standard)
        {
            if (ratioWidth * 2L == ratioHeight * 3L)
            {
                return (1536, 1024);
            }

            if (ratioWidth * 3L == ratioHeight * 2L)
            {
                return (1024, 1536);
            }
        }

        var ratio = (double)ratioWidth / ratioHeight;
        var target = Math.Min(
            resolution switch
            {
                ImageResolution.Standard => 1024 * 1024,
                ImageResolution.High => 2048 * 2048,
                _ => MaxPixels,
            },
            MaxEdge * (double)MaxEdge * Math.Min(ratio, 1 / ratio));

        var best = (Width: 0, Height: 0);
        var bestRatioError = double.MaxValue;
        var bestPixelsError = double.MaxValue;
        for (var width = Step; width <= MaxEdge; width += Step)
        {
            var below = (int)(width / ratio / Step) * Step;
            for (var height = below; height <= below + Step; height += Step)
            {
                var pixels = width * height;
                var pixelsError = Math.Abs(pixels - target);
                if (!IsAllowed(width, height) || pixelsError > target * Tolerance)
                {
                    continue;
                }

                // Zero for an exact ratio: equal fractions divide to the same double.
                var ratioError = Math.Abs(((double)width / height) - ratio);
                if (ratioError < bestRatioError || (ratioError == bestRatioError && pixelsError < bestPixelsError))
                {
                    (best, bestRatioError, bestPixelsError) = ((width, height), ratioError, pixelsError);
                }
            }
        }

        return best;
    }

    private static bool IsAllowed(int width, int height) =>
        height is > 0 and <= MaxEdge
        && width <= height * MaxRatio
        && height <= width * MaxRatio
        && width * height is >= MinPixels and <= MaxPixels;

    private static string Format((int Width, int Height) size) =>
        string.Create(CultureInfo.InvariantCulture, $"{size.Width}x{size.Height}");
}
