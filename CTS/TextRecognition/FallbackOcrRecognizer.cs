using System.Windows.Media.Imaging;

namespace CircleToSearch.TextRecognition;

// Keeps text selectable when the primary recognizer cannot answer, e.g. Google Lens while offline.
public sealed class FallbackOcrRecognizer(IOcrRecognizer primary, IOcrRecognizer fallback) : IOcrRecognizer
{
    public async Task<OcrRecognitionOutcome> RecognizeAsync(
        BitmapSource source,
        string? requestedLanguageTag,
        CancellationToken cancellationToken)
    {
        var outcome = await primary.RecognizeAsync(source, requestedLanguageTag, cancellationToken).ConfigureAwait(false);
        if (outcome.Status is OcrRecognitionStatus.Success or OcrRecognitionStatus.NoText or OcrRecognitionStatus.Canceled)
            return outcome;
        if (cancellationToken.IsCancellationRequested) return OcrRecognitionOutcome.Canceled();
        return await fallback.RecognizeAsync(source, requestedLanguageTag, cancellationToken).ConfigureAwait(false);
    }
}
