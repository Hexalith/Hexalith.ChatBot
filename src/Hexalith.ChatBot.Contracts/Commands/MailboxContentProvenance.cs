namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Metadata-only provenance summary for inbound mailbox message subject and content without raw plaintext.
/// </summary>
/// <param name="SubjectPresent">Indicates whether the provider message included a non-empty subject.</param>
/// <param name="SubjectDigestSha256">Optional lower-hex <c>sha256:</c> digest of the normalized subject.</param>
/// <param name="ContentPresent">Indicates whether the provider message included non-empty content.</param>
/// <param name="ContentMediaType">Optional MIME media-type essence (for example, <c>text/plain</c> or <c>text/html</c>).</param>
/// <param name="ContentDigestSha256">Optional lower-hex <c>sha256:</c> digest of the normalized content.</param>
/// <param name="ContentByteLength">Optional non-negative UTF-8 byte length of the content.</param>
/// <param name="ProvenanceVersion">Version token of the provenance mapping schema.</param>
public sealed record MailboxContentProvenance(
    bool SubjectPresent,
    string? SubjectDigestSha256,
    bool ContentPresent,
    string? ContentMediaType,
    string? ContentDigestSha256,
    long? ContentByteLength,
    string ProvenanceVersion)
{
    /// <summary>Current provenance mapping schema version token.</summary>
    public const string CurrentProvenanceVersion = "mailbox-content-provenance.v1";
}
