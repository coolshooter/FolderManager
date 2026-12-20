using System.Text;

namespace FolderManager.Core;

/// <summary>
/// Reads small editable text files and bounded byte pages from large documents.
/// </summary>
public sealed class TextDocument
{
    /// <summary>
    /// Sets the maximum file size, in bytes, that the editor loads as one document.
    /// </summary>
    public const int EditableBytes = 512 * 1024;

    /// <summary>
    /// Sets the size, in bytes, of each page used for larger documents.
    /// </summary>
    public const int PageBytes = 24 * 1024;
    private readonly string path;
    private readonly Encoding encoding;
    private readonly int preamble;
    private long savedLength;
    private DateTime savedWrite;

    private TextDocument(string path, Encoding encoding, int preamble, FileInfo file)
    {
        this.path = path;
        this.encoding = encoding;
        this.preamble = preamble;
        savedLength = file.Length;
        savedWrite = file.LastWriteTimeUtc;
        IsPaged = savedLength > EditableBytes;
    }

    public bool IsPaged { get; }
    public long Length => Math.Max(0, savedLength - preamble);
    public long PageCount => Math.Max(1, (Length + PageBytes - 1) / PageBytes);

    /// <summary>
    /// Detects the document's encoding, BOM, and whether the preview looks like text.
    /// </summary>
    public static async Task<TextDocument> OpenAsync(string path, CancellationToken token = default)
    {
        await using var stream = OpenRead(path);
        var header = new byte[Math.Min(4096, stream.Length)];
        await stream.ReadExactlyAsync(header, token);
        (Encoding encoding, int bom) = header switch
        {
            [0xFF, 0xFE, 0, 0, ..] => (new UTF32Encoding(false, true), 4),
            [0, 0, 0xFE, 0xFF, ..] => (new UTF32Encoding(true, true), 4),
            [0xEF, 0xBB, 0xBF, ..] => (new UTF8Encoding(true), 3),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            _ => (new UTF8Encoding(false), 0)
        };
        if (bom == 0 && header.Any(value => value == 0))
        {
            throw new IOException("This file appears to be binary. Open it in its default Windows app instead.");
        }

        if (bom == 0)
        {
            var probe = stream.Length <= EditableBytes ? new byte[stream.Length] : header;
            if (!ReferenceEquals(probe, header))
            {
                stream.Position = 0;
                await stream.ReadExactlyAsync(probe, token);
            }

            try
            {
                var decoder = new UTF8Encoding(false, true).GetDecoder();
                decoder.GetCharCount(probe, 0, probe.Length, flush: stream.Length <= probe.Length);
            }
            catch (DecoderFallbackException)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                encoding = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
            }
        }

        return new TextDocument(path, encoding, bom, new FileInfo(path));
    }

    /// <summary>
    /// Loads ordinary documents in full, without normalizing line endings.
    /// </summary>
    public async Task<string> ReadEditableAsync(CancellationToken token = default)
    {
        if (IsPaged)
        {
            throw new InvalidOperationException("This file is open in read-only large-file mode.");
        }

        await using var stream = OpenRead(path);
        if (stream.Length > EditableBytes)
        {
            throw new IOException("The file grew while opening. Reopen it to use large-file mode.");
        }

        var bytes = new byte[Math.Max(0, stream.Length - preamble)];
        stream.Position = preamble;
        await stream.ReadExactlyAsync(bytes, token);
        return encoding.GetString(bytes);
    }

    /// <summary>
    /// Reads one page without splitting UTF-8 sequences or UTF-16 surrogate pairs at its edges.
    /// </summary>
    public async Task<string> ReadPageAsync(long page, CancellationToken token = default)
    {
        page = Math.Clamp(page, 0, PageCount - 1);
        await using var stream = OpenRead(path);
        long last = Math.Min(stream.Length, savedLength);
        long start = await AlignAsync(Math.Min(last, preamble + page * PageBytes));
        long end = await AlignAsync(Math.Min(last, preamble + (page + 1) * PageBytes));
        if (start >= end)
        {
            return "";
        }

        var bytes = new byte[end - start];
        stream.Position = start;
        int read = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        return encoding.GetString(bytes, 0, read);

        async Task<long> AlignAsync(long position)
        {
            if (position <= preamble || position >= last)
            {
                return position;
            }

            if (encoding is UTF8Encoding)
            {
                byte[] buffer = new byte[4];
                stream.Position = position;
                int available = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
                for (int index = 0; index < available && (buffer[index] & 0xC0) == 0x80; index++)
                {
                    position++;
                }
            }
            else if (encoding is UnicodeEncoding)
            {
                byte[] pair = new byte[2];
                stream.Position = position;
                if (await stream.ReadAtLeastAsync(pair, 2, false, token) == 2)
                {
                    int unit = encoding.CodePage == 1200 ? pair[0] | pair[1] << 8 : pair[0] << 8 | pair[1];
                    if (char.IsLowSurrogate((char)unit)) position += 2;
                }
            }

            return position;
        }
    }

    /// <summary>
    /// Saves an editable document in its original encoding, checking for external changes.
    /// </summary>
    public async Task SaveAsync(string text, CancellationToken token = default)
    {
        if (IsPaged)
        {
            throw new InvalidOperationException("Large files are read-only in the built-in editor.");
        }

        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".foldermanager-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, text, encoding, token);
            var current = new FileInfo(path);
            if (!current.Exists || current.LastWriteTimeUtc != savedWrite || current.Length != savedLength)
            {
                throw new IOException("The file changed outside this editor. Reopen it before saving changes.");
            }

            File.Replace(temporary, path, null);
            current.Refresh();
            savedLength = current.Length;
            savedWrite = current.LastWriteTimeUtc;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>
    /// Counts whitespace-delimited words in the supplied text.
    /// </summary>
    public static int CountWords(string text)
    {
        int count = 0;
        bool inWord = false;
        foreach (char character in text)
        {
            bool word = !char.IsWhiteSpace(character);
            if (word && !inWord) count++;
            inWord = word;
        }

        return count;
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, PageBytes, FileOptions.Asynchronous);
}
