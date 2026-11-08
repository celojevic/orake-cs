using Orake.Common.Storage;
using Orake.Common.Text;

namespace Orake.Storage.LegacyFiles;

/// <summary>VB6 HandleEditNews: <c>news.txt</c> in the data folder, the text followed by a line break.</summary>
public sealed class LegacyNewsStore : INewsStore
{
    private readonly LegacyFileLayout _layout;

    public LegacyNewsStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public Task SaveAsync(string text, CancellationToken cancellationToken = default) =>
        LegacyFileLayout.WriteAtomicAsync(_layout.Combine("news.txt"), VbString.Ansi.GetBytes(text + "\r\n"), cancellationToken);
}
