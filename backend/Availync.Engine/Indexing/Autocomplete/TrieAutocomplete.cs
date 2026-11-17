
using System;
using System.Collections.Generic;
using System.Linq;

namespace Availync.Engine.Indexing.Autocomplete
{
    public class TrieAutocomplete
    {
        private readonly TrieNode _root = new();

        // Initial local services supported by Availync alrready in the arr
        private static readonly string[] InitialServices =
        {
            "AC Repair",
            "Electrician",
            "Plumbing",
            "Painting",
            "Carpentry",
            "Appliance Repair",
            "Home Cleaning",
            "Pest Control",
            "Roofing",
            "Locksmith"
        };

        public TrieAutocomplete(bool loadInitialServices = false)
        {
            if (loadInitialServices)
            {
                foreach (string service in InitialServices)
                {
                    Insert(service);
                }
            }
        }

        private static string Normalize(string word)
        {
            if (word is null)
                throw new ArgumentNullException(nameof(word));

            return word.Trim().ToUpperInvariant();
        }

        public void Insert(string word)
        {
            string normalized = Normalize(word);

            if (normalized.Length == 0)
                return;

            TrieNode current = _root;

            foreach (char character in normalized)
            {
                if (!current.Children.TryGetValue(
                    character, out TrieNode? child))
                {
                    child = new TrieNode();
                    current.Children.Add(character, child);
                }

                current = child;
            }

            if (!current.IsEndOfWord)
            {
                current.IsEndOfWord = true;
                current.StoredWord = word.Trim();
            }
        }

        public bool Remove(string word)
        {
            string normalized = Normalize(word);

            if (normalized.Length == 0)
                return false;

            bool removed = false;

            RemoveRecursive(_root, normalized, 0, ref removed);

            return removed;
        }

        private static bool RemoveRecursive(
            TrieNode node,
            string word,
            int index,
            ref bool removed)
        {
            if (index == word.Length)
            {
                if (!node.IsEndOfWord)
                    return false;

                node.IsEndOfWord = false;
                node.StoredWord = null;
                removed = true;
            }
            else
            {
                char character = word[index];

                if (!node.Children.TryGetValue(
                    character, out TrieNode? child))
                    return false;

                bool shouldPrune = RemoveRecursive(
                    child, word, index + 1, ref removed);

                if (shouldPrune)
                    node.Children.Remove(character);
            }

            return !node.IsEndOfWord && node.Children.Count == 0;
        }

        public IReadOnlyList<string> Suggest(
            string prefix,
            int maxResults = 10)
        {
            if (maxResults <= 0)
                return Array.Empty<string>();

            string normalized = Normalize(prefix);

            TrieNode? prefixNode = FindPrefixNode(normalized);

            if (prefixNode == null)
                return Array.Empty<string>();

            var results = new List<string>();

            CollectSuggestions(prefixNode, results, maxResults);

            return results;
        }

        private TrieNode? FindPrefixNode(string prefix)
        {
            TrieNode current = _root;

            foreach (char character in prefix)
            {
                if (!current.Children.TryGetValue(
                    character, out TrieNode? child))
                    return null;

                current = child;
            }

            return current;
        }

        private static void CollectSuggestions(
            TrieNode node,
            List<string> results,
            int maxResults)
        {
            if (results.Count >= maxResults)
                return;

            if (node.IsEndOfWord && node.StoredWord != null)
                results.Add(node.StoredWord);

            foreach (char character in node.Children.Keys.OrderBy(c => c))
            {
                if (results.Count >= maxResults)
                    return;

                CollectSuggestions(
                    node.Children[character],
                    results,
                    maxResults);
            }
        }
    }
}
