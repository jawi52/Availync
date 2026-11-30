using System.Collections.Generic;

namespace Availync.Engine.Indexing.Autocomplete
{
    public class TrieNode
    {

        public Dictionary<char, TrieNode> Children { get; } = new();

        public bool IsEndOfWord { get; set; }

        public string? StoredWord { get; set; }
    }
}
