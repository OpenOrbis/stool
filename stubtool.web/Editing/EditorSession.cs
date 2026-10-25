using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace stubtool.web.Editing;

/// <summary>
/// One user's working copy of the json file and the changes they have made to it
/// </summary>
public sealed class EditorSession
{
    private EditorSession(JsonArray p_Root, JsonFileFormat p_Format, string p_BaseCommitSha)
    {
        Root = p_Root;
        Format = p_Format;
        BaseCommitSha = p_BaseCommitSha;
    }

    /// <summary>The list of modules</summary>
    public JsonArray Root { get; }

    public JsonFileFormat Format { get; }

    /// <summary>The commit the file was downloaded from, used as the parent of the pull request commit</summary>
    public string BaseCommitSha { get; }

    public DateTimeOffset LoadedAt { get; } = DateTimeOffset.Now;

    public DateTimeOffset LastAccessed { get; set; } = DateTimeOffset.Now;

    public ChangeTracker Changes { get; } = new();

    /// <summary>The pull request opened from this session, if any</summary>
    public string? PullRequestUrl { get; set; }

    public static EditorSession Load(byte[] p_Content, string p_BaseCommitSha)
    {
        var s_Format = JsonFileFormat.Detect(p_Content);
        var s_Root = JsonNode.Parse(JsonFileFormat.StripBom(p_Content)) as JsonArray
            ?? throw new InvalidDataException("Expected the json file to contain an array of modules.");

        return new EditorSession(s_Root, s_Format, p_BaseCommitSha);
    }

    public byte[] Serialize() => JsonFileWriter.Write(Root, Format);
}

/// <summary>
/// Keeps each user's session alive across page reloads and reconnects, keyed by GitHub user id
/// </summary>
public sealed class EditorSessionStore
{
    private static readonly TimeSpan c_IdleTimeout = TimeSpan.FromHours(12);

    private readonly ConcurrentDictionary<string, EditorSession> m_Sessions = new();

    public EditorSession? Get(string p_UserId)
    {
        // Sessions hold a full copy of the json, so drop the ones nobody has touched in a while
        foreach (var (s_Key, s_Session) in m_Sessions)
            if (DateTimeOffset.Now - s_Session.LastAccessed > c_IdleTimeout)
                m_Sessions.TryRemove(s_Key, out _);

        if (!m_Sessions.TryGetValue(p_UserId, out var s_Result))
            return null;

        s_Result.LastAccessed = DateTimeOffset.Now;
        return s_Result;
    }

    public void Set(string p_UserId, EditorSession p_Session) => m_Sessions[p_UserId] = p_Session;

    public void Remove(string p_UserId) => m_Sessions.TryRemove(p_UserId, out _);
}
