using Orake.Common.Persistence;
using Orake.Common.Storage;

namespace Orake.Storage.LegacyFiles;

/// <summary>
/// <c>switches.ini</c> ([Switches] SwitchNName) and <c>variables.ini</c> ([Variables] VariableNName), written like
/// VB6 <c>SaveSwitches</c>/<c>SaveVariables</c> (other keys in the files are kept).
/// </summary>
public sealed class LegacyEventNameStore : IEventNameStore
{
    private readonly LegacyFileLayout _layout;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public LegacyEventNameStore(LegacyFileLayout layout)
    {
        _layout = layout;
    }

    public Task SaveSwitchNamesAsync(IReadOnlyList<string> names, CancellationToken cancellationToken = default) =>
        SaveAsync("switches.ini", "Switches", "Switch", names.ToArray(), cancellationToken);

    public Task SaveVariableNamesAsync(IReadOnlyList<string> names, CancellationToken cancellationToken = default) =>
        SaveAsync("variables.ini", "Variables", "Variable", names.ToArray(), cancellationToken);

    private async Task SaveAsync(string file, string section, string keyPrefix, string[] names, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var path = _layout.Combine(file);
            await Task.Run(() =>
            {
                var ini = IniFile.Load(path);
                for (var i = 1; i < names.Length; i++)
                {
                    ini.Set(section, $"{keyPrefix}{i}Name", names[i] ?? string.Empty);
                }

                ini.Save(path);
            }, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }
}
