using System;
using System.Collections.Generic;
using System.Linq;

namespace Availync.Engine.Indexing.Autocomplete
{
    public class TrieAutocomplete
    {
        private readonly TrieNode _root = new();
        private readonly Dictionary<string, string> _storedWords = new(StringComparer.Ordinal);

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
                string displayWord = word.Trim();
                current.IsEndOfWord = true;
                current.StoredWord = displayWord;
                _storedWords[normalized] = displayWord;
            }
        }

        public bool Remove(string word)
        {
            string normalized = Normalize(word);

            if (normalized.Length == 0)
                return false;

            bool removed = false;

            RemoveRecursive(_root, normalized, 0, ref removed);

            if (removed)
                _storedWords.Remove(normalized);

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
            var results = new List<string>(maxResults);

            TrieNode? prefixNode = FindPrefixNode(normalized);
            if (prefixNode != null)
            {
                CollectSuggestions(prefixNode, results, maxResults);
            }

            if (results.Count >= maxResults || normalized.Length < 3)
                return results;

            int maxDist = normalized.Length <= 5 ? 1 : 2;
            var seen = new HashSet<string>(results, StringComparer.OrdinalIgnoreCase);
            var fuzzyMatches = new List<(int Distance, string Word)>();

            foreach (var (normCandidate, displayWord) in _storedWords)
            {
                if (seen.Contains(displayWord))
                    continue;

                int best = BoundedDamerauLevenshtein(normalized.AsSpan(), normCandidate.AsSpan(), maxDist);

                if (normCandidate.Length > normalized.Length &&
                    (normalized.Length >= 4 || normCandidate[0] == normalized[0]) &&
                    normCandidate[normalized.Length - 1] != ' ')
                {
                    int prefixDist = BoundedDamerauLevenshtein(
                        normalized.AsSpan(),
                        normCandidate.AsSpan(0, normalized.Length),
                        maxDist);
                    if (prefixDist < best)
                        best = prefixDist;
                }

                if (best <= maxDist)
                    fuzzyMatches.Add((best, displayWord));
            }

            if (fuzzyMatches.Count == 0)
                return results;

            fuzzyMatches.Sort(static (a, b) =>
            {
                int cmp = a.Distance.CompareTo(b.Distance);
                return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Word, b.Word);
            });

            foreach (var (_, word) in fuzzyMatches)
            {
                if (results.Count >= maxResults)
                    break;
                if (seen.Add(word))
                    results.Add(word);
            }

            return results;
        }

        /// <summary>
        /// Bounded Optimal String Alignment (restricted Damerau-Levenshtein) distance supporting
        /// insertions, deletions, substitutions, and adjacent transpositions.
        /// Returns <paramref name="maxDistance"/> + 1 when the distance exceeds the threshold.
        /// </summary>
        public static int BoundedDamerauLevenshtein(
            ReadOnlySpan<char> source,
            ReadOnlySpan<char> target,
            int maxDistance)
        {
            int n = source.Length;
            int m = target.Length;
            int impossible = maxDistance + 1;

            if (Math.Abs(n - m) > maxDistance)
                return impossible;
            if (n == 0)
                return m <= maxDistance ? m : impossible;
            if (m == 0)
                return n <= maxDistance ? n : impossible;

            int rowLen = m + 1;
            Span<int> prevPrev = rowLen <= 64 ? stackalloc int[rowLen] : new int[rowLen];
            Span<int> prev = rowLen <= 64 ? stackalloc int[rowLen] : new int[rowLen];
            Span<int> curr = rowLen <= 64 ? stackalloc int[rowLen] : new int[rowLen];

            for (int j = 0; j <= m; j++)
                prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                int rowMin = curr[0];

                for (int j = 1; j <= m; j++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;

                    int delete = prev[j] + 1;
                    int insert = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    int best = Math.Min(Math.Min(delete, insert), sub);

                    if (i > 1 && j > 1 &&
                        source[i - 1] == target[j - 2] &&
                        source[i - 2] == target[j - 1])
                    {
                        int transpose = prevPrev[j - 2] + 1;
                        if (transpose < best)
                            best = transpose;
                    }

                    curr[j] = best;
                    if (best < rowMin)
                        rowMin = best;
                }

                if (rowMin > maxDistance)
                    return impossible;

                var tmp = prevPrev;
                prevPrev = prev;
                prev = curr;
                curr = tmp;
            }

            return prev[m] <= maxDistance ? prev[m] : impossible;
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
