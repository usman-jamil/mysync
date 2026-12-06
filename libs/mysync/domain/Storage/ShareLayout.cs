using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using MySync.Domain.Content;
using MySync.Domain.KeyValues;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Domain.Shares;

namespace MySync.Domain.Storage;

/// <summary>
/// The one place blob names are composed (CLAUDE.md §6). Provider-agnostic: an S3 provider uses
/// the same keys. An instance per share keeps a later move to one container per share to a
/// change of <see cref="Prefix"/>.
/// </summary>
/// <example>
/// <code>
/// shares/&lt;shareId&gt;/manifest.json
/// shares/&lt;shareId&gt;/manifests/0000000017.json
/// shares/&lt;shareId&gt;/objects/9f/9f86d0…
/// </code>
/// </example>
public sealed class ShareLayout
{
    private const string ManifestHistoryExtension = ".json";
    private const string DocumentExtension = ".json";
    private const int RevisionDigits = 10;

    private ShareLayout(ShareId shareId)
    {
        ShareId = shareId;
        Prefix = $"shares/{shareId}/";
        Manifest = Prefix + "manifest.json";
        ManifestHistoryPrefix = Prefix + "manifests/";
        ObjectsPrefix = Prefix + "objects/";
        Publications = Prefix + "publications.json";
        NotesPrefix = Prefix + "notes/";
        KvPrefix = Prefix + "kv/";
    }

    /// <summary>Every share name: <c>aliases/&lt;name&gt;</c>, one blob each. Not per share, so not under <see cref="Prefix"/>.</summary>
    public const string AliasesPrefix = "aliases/";

    public ShareId ShareId { get; }

    /// <summary><c>aliases/&lt;name&gt;</c>: the share name's only record, pointing at its share ID.</summary>
    public static string Alias(ShareName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return AliasesPrefix + name.Value;
    }

    /// <summary>The name of an alias blob; canonical names only, so a stray blob under <c>aliases/</c> is never taken for one.</summary>
    public static bool TryParseAlias(string blobName, [NotNullWhen(true)] out ShareName? name)
    {
        ArgumentNullException.ThrowIfNull(blobName);
        name = null;
        if (!blobName.StartsWith(AliasesPrefix, StringComparison.Ordinal)
            || !ShareName.TryCreate(blobName[AliasesPrefix.Length..], out ShareName? parsed, out _)
            || !string.Equals(Alias(parsed), blobName, StringComparison.Ordinal))
        {
            return false;
        }

        name = parsed;
        return true;
    }

    public string Prefix { get; }

    /// <summary>HEAD: the single commit point.</summary>
    public string Manifest { get; }

    public string ManifestHistoryPrefix { get; }

    public string ObjectsPrefix { get; }

    /// <summary>The share's publication records (<c>mysync publish</c>), ETag-guarded like HEAD.</summary>
    public string Publications { get; }

    /// <summary>The share's notes (<c>mysync notes</c>): <c>notes/&lt;noteId&gt;.json</c>, one blob each. Not files: in no manifest.</summary>
    public string NotesPrefix { get; }

    /// <summary>The share's key/value pairs (<c>mysync kv</c>): <c>kv/&lt;key&gt;.json</c>, one blob each. Not files: in no manifest.</summary>
    public string KvPrefix { get; }

    public string Note(NoteId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return NotesPrefix + id.Value + DocumentExtension;
    }

    /// <summary>The ID of a note blob in this share; canonical names only, so a stray blob is never taken for a note.</summary>
    public bool TryParseNote(string blobName, [NotNullWhen(true)] out NoteId? id)
    {
        ArgumentNullException.ThrowIfNull(blobName);
        id = null;
        if (!blobName.StartsWith(NotesPrefix, StringComparison.Ordinal)
            || !blobName.EndsWith(DocumentExtension, StringComparison.Ordinal)
            || !NoteId.TryParse(blobName[NotesPrefix.Length..^DocumentExtension.Length], out NoteId? parsed)
            || !string.Equals(Note(parsed), blobName, StringComparison.Ordinal))
        {
            return false;
        }

        id = parsed;
        return true;
    }

    public string Kv(KvKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return KvPrefix + key.Value + DocumentExtension;
    }

    /// <summary>The key of a key/value blob in this share; canonical names only.</summary>
    public bool TryParseKv(string blobName, [NotNullWhen(true)] out KvKey? key)
    {
        ArgumentNullException.ThrowIfNull(blobName);
        key = null;
        if (blobName.Length <= KvPrefix.Length + DocumentExtension.Length
            || !blobName.StartsWith(KvPrefix, StringComparison.Ordinal)
            || !blobName.EndsWith(DocumentExtension, StringComparison.Ordinal)
            || !KvKey.TryCreate(blobName[KvPrefix.Length..^DocumentExtension.Length], out KvKey? parsed)
            || !string.Equals(Kv(parsed), blobName, StringComparison.Ordinal))
        {
            return false;
        }

        key = parsed;
        return true;
    }

    public static ShareLayout For(ShareId shareId)
    {
        ArgumentNullException.ThrowIfNull(shareId);
        return new ShareLayout(shareId);
    }

    /// <summary>Zero-padded to 10 digits, so names sort in revision order.</summary>
    public string ManifestHistory(Revision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        return ManifestHistoryPrefix
            + revision.Value.ToString("D" + RevisionDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            + ManifestHistoryExtension;
    }

    public string ObjectBlob(ContentHash hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        return $"{ObjectsPrefix}{hash.FanOut}/{hash.Value}";
    }

    /// <summary>
    /// The hash of an object blob in this share. Only the canonical name is accepted (right
    /// share, right fan-out folder, lowercase), so a stray blob is never mistaken for an object.
    /// </summary>
    public bool TryParseObject(string blobName, [NotNullWhen(true)] out ContentHash? hash)
    {
        ArgumentNullException.ThrowIfNull(blobName);
        hash = null;

        if (!blobName.StartsWith(ObjectsPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string name = blobName[(blobName.LastIndexOf('/') + 1)..];

        if (!ContentHash.TryParse(name, out ContentHash? parsed)
            || !string.Equals(ObjectBlob(parsed), blobName, StringComparison.Ordinal))
        {
            return false;
        }

        hash = parsed;
        return true;
    }

    /// <summary>The revision of a history manifest blob in this share; canonical names only.</summary>
    public bool TryParseManifestHistory(string blobName, [NotNullWhen(true)] out Revision? revision)
    {
        ArgumentNullException.ThrowIfNull(blobName);
        revision = null;

        if (!blobName.StartsWith(ManifestHistoryPrefix, StringComparison.Ordinal)
            || !blobName.EndsWith(ManifestHistoryExtension, StringComparison.Ordinal))
        {
            return false;
        }

        string digits = blobName[ManifestHistoryPrefix.Length..^ManifestHistoryExtension.Length];

        if (!digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            || !Revision.TryCreate(value, out Revision? parsed)
            || !string.Equals(ManifestHistory(parsed), blobName, StringComparison.Ordinal))
        {
            return false;
        }

        revision = parsed;
        return true;
    }
}
