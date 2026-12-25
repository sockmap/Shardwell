using Shardwell.Core.Paths;

namespace Shardwell.Core.Format;

internal static class TreeValidator
{
    public static void Require(TreeDocument tree, string objectName)
    {
        if (tree.Entries is null)
        {
            throw new DamagedObjectException(objectName, "the folder listing has no entries field");
        }

        string? previous = null;
        foreach (var entry in tree.Entries)
        {
            if (entry is null || !NameRules.IsStorable(entry.Name))
            {
                throw new DamagedObjectException(objectName, "the folder listing contains an unsafe name");
            }

            if (previous is not null && string.CompareOrdinal(previous, entry.Name) >= 0)
            {
                throw new DamagedObjectException(objectName, "the folder listing is not sorted or repeats a name");
            }

            if (!HasMatchingContent(entry))
            {
                throw new DamagedObjectException(objectName, $"the entry '{entry.Name}' is incomplete");
            }

            previous = entry.Name;
        }
    }

    private static bool HasMatchingContent(TreeEntry entry) => entry.Kind switch
    {
        EntryKind.File => entry.Size >= 0 && entry.Tree is null && entry.Target is null && (entry.Size == 0) == (entry.Chunks is null),
        EntryKind.Directory => entry.Tree is not null && entry.Chunks is null && entry.Target is null,
        EntryKind.Link => entry.Target is not null && entry.Chunks is null && entry.Tree is null,
        _ => false,
    };
}
