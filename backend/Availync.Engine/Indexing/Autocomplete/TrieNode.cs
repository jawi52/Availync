using System.Collections.Generic;

//organized them in this way so i can use the structure with the auto complete file
namespace Availync.Engine.Indexing.Autocomplete
{
    public class TrieNode
    {
        //sorted dictionary to give the user suggestions in order of alphabets
        public Dictionary<char, TrieNode> Children { get; } = new();

        //bcz we are making in the tree it can differentiate between car cart so that's why we used a bool to control it.
        public bool IsEndOfWord { get; set; }
        
        public string? StoredWord { get; set; }
    }
}
