using System.Collections.Concurrent;
using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public sealed class AudioFileSelector
{
    private static readonly string[] SupportedExtensions = { ".mp3", ".wav", ".m4a", ".ogg" };

    private sealed class RuleSelectionState
    {
        public int SequentialIndex;
        public List<string> ShuffleBag = new();
    }

    private readonly ConcurrentDictionary<Guid, RuleSelectionState> _states = new();
    private readonly Random _random;

    public AudioFileSelector(Random? random = null)
    {
        _random = random ?? Random.Shared;
    }

    public IReadOnlyList<string> ResolveAvailableFiles(AnnouncementRule rule)
    {
        var result = new List<string>();
        if (rule.SourceType == AudioSourceType.Folder)
        {
            foreach (var folder in rule.AudioPaths)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                    continue;

                var files = Directory.EnumerateFiles(folder)
                    .Where(f => SupportedExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
                result.AddRange(files);
            }
        }
        else
        {
            foreach (var path in rule.AudioPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                    result.Add(path);
            }
        }

        return result;
    }

    public string? SelectNextFile(AnnouncementRule rule)
    {
        var files = ResolveAvailableFiles(rule);
        if (files.Count == 0)
            return null;

        if (files.Count == 1)
            return files[0];

        var state = _states.GetOrAdd(rule.Id, _ => new RuleSelectionState());
        lock (state)
        {
            switch (rule.SelectionMode)
            {
                case FileSelectionMode.Sequential:
                {
                    var idx = state.SequentialIndex % files.Count;
                    state.SequentialIndex = (idx + 1) % files.Count;
                    return files[idx];
                }
                case FileSelectionMode.Random:
                {
                    return files[_random.Next(files.Count)];
                }
                case FileSelectionMode.ShuffleBag:
                {
                    // Remove any files that no longer exist in the resolved list
                    state.ShuffleBag.RemoveAll(f => !files.Contains(f, StringComparer.OrdinalIgnoreCase));
                    if (state.ShuffleBag.Count == 0)
                    {
                        state.ShuffleBag.AddRange(files);
                        // Fisher-Yates shuffle
                        for (int i = state.ShuffleBag.Count - 1; i > 0; i--)
                        {
                            int j = _random.Next(i + 1);
                            (state.ShuffleBag[i], state.ShuffleBag[j]) = (state.ShuffleBag[j], state.ShuffleBag[i]);
                        }
                    }

                    var next = state.ShuffleBag[^1];
                    state.ShuffleBag.RemoveAt(state.ShuffleBag.Count - 1);
                    return next;
                }
                default:
                    return files[0];
            }
        }
    }
}
