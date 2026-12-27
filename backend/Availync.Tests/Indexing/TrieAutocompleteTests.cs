using Availync.Engine.Indexing.Autocomplete;
using Xunit;

namespace Availync.Tests.Indexing.Autocomplete
{
    public class TrieAutocompleteTests
    {
        [Fact]
        public void Constructor_LoadsInitialServices()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Contains("AC Repair", trie.Suggest("AC"));
            Assert.Contains("Electrician", trie.Suggest("Elec"));
        }

        [Fact]
        public void Suggest_IsCaseInsensitive()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Contains("Plumbing", trie.Suggest("plumb"));
        }

        [Fact]
        public void Suggest_TrimsWhitespace()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Contains("Painting", trie.Suggest("  paint  "));
        }

        [Fact]
        public void Suggest_ReturnsEmptyForUnknownPrefix()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Empty(trie.Suggest("Dentist"));
        }

        [Fact]
        public void Insert_DoesNotCreateDuplicates()
        {
            var trie = new TrieAutocomplete();

            trie.Insert("Electrician");
            trie.Insert("ELECTRICIAN");
            trie.Insert(" electrician ");

            Assert.Single(trie.Suggest("elec"));
        }

        [Fact]
        public void Remove_PreservesWordsWithSharedPrefixes()
        {
            var trie = new TrieAutocomplete();

            trie.Insert("AC Repair");
            trie.Insert("AC Installation");

            Assert.True(trie.Remove("AC Repair"));

            Assert.Equal(
                new[] { "AC Installation" },
                trie.Suggest("AC"));
        }

        [Fact]
        public void EmptyPrefix_ReturnsAllInitialServices()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Equal(10, trie.Suggest("").Count);
        }

        [Fact]
        public void Suggest_RespectsMaximumResults()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Equal(3, trie.Suggest("", 3).Count);
        }

        [Fact]
        public void Remove_MissingWordReturnsFalse()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.False(trie.Remove("Gardening"));
        }

        [Fact]
        public void Suggest_AdjacentTranspositions_ReturnsExpectedFuzzyMatches()
        {
            var trie = new TrieAutocomplete();
            trie.Insert("Plumber");
            trie.Insert("AC Repair");
            trie.Insert("Plumbing");

            Assert.Equal(new[] { "Plumber" }, trie.Suggest("plubmer", 3));
            Assert.Equal(new[] { "AC Repair" }, trie.Suggest("ac repiar", 3));
            Assert.Contains("Plumbing", trie.Suggest("plubm", 5));
        }

        [Fact]
        public void Suggest_InsertionDeletionSubstitution_ReturnsExpectedMatches()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Contains("Electrician", trie.Suggest("elctrician", 5)); // deletion
            Assert.Contains("Painting", trie.Suggest("paintng", 5));       // deletion
            Assert.Contains("Roofing", trie.Suggest("rooffing", 5));       // insertion
            Assert.Contains("Locksmith", trie.Suggest("locksmoth", 5));    // substitution
        }

        [Fact]
        public void Suggest_ShortQueryUnderLengthThree_DoesNotRunFuzzyFallback()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            Assert.Empty(trie.Suggest("px", 5));
            Assert.Empty(trie.Suggest("az", 5));
        }

        [Fact]
        public void Suggest_ExactPrefixMatchesAlwaysRankFirstAndSkipFuzzyWhenFull()
        {
            var trie = new TrieAutocomplete();
            trie.Insert("AC Repair");
            trie.Insert("AC Removal");
            trie.Insert("AD Repair");

            var fullExact = trie.Suggest("AC", 2);
            Assert.Equal(new[] { "AC Removal", "AC Repair" }, fullExact);

            var mixed = trie.Suggest("AC Re", 3);
            Assert.Equal(new[] { "AC Removal", "AC Repair", "AD Repair" }, mixed);
        }

        [Fact]
        public void Suggest_EnforcesBoundedEditDistanceThresholds()
        {
            var trie = new TrieAutocomplete();
            trie.Insert("Paint");      // len 5
            trie.Insert("Electrician"); // len 11

            // Length 3-5 allows max distance 1
            Assert.Contains("Paint", trie.Suggest("pait", 5));   // distance 1
            Assert.Empty(trie.Suggest("pxznt", 5));              // distance 2 -> rejected

            // Length >= 6 allows max distance 2
            Assert.Contains("Electrician", trie.Suggest("elctrican", 5)); // distance 2
            Assert.Empty(trie.Suggest("exctricanx", 5));                  // distance 3 -> rejected
        }

        [Fact]
        public void Suggest_DeduplicatesAndSortsFuzzyByDistanceThenLexicographic()
        {
            var trie = new TrieAutocomplete();
            trie.Insert("Plumbing");
            trie.Insert("Plumber");
            trie.Insert("Plumb");

            var exactAndFuzzy = trie.Suggest("plubm", 5);
            Assert.Equal(exactAndFuzzy.Distinct(StringComparer.OrdinalIgnoreCase).Count(), exactAndFuzzy.Count);
            Assert.Equal("Plumb", exactAndFuzzy[0]); // distance 1 exact length match
        }

        [Fact]
        public void Remove_ExcludesWordFromFuzzyFallback()
        {
            var trie = new TrieAutocomplete();
            trie.Insert("Plumber");
            trie.Insert("Plumbing");

            Assert.True(trie.Remove("Plumber"));

            Assert.DoesNotContain("Plumber", trie.Suggest("plubmer", 5));
        }

        [Fact]
        public void BoundedDamerauLevenshtein_HandlesTranspositionAndEarlyCutoff()
        {
            Assert.Equal(1, TrieAutocomplete.BoundedDamerauLevenshtein("PLUBMER", "PLUMBER", 2));
            Assert.Equal(1, TrieAutocomplete.BoundedDamerauLevenshtein("REPIAR", "REPAIR", 1));
            Assert.Equal(2, TrieAutocomplete.BoundedDamerauLevenshtein("ELCTRICAN", "ELECTRICIAN", 2));
            Assert.Equal(2, TrieAutocomplete.BoundedDamerauLevenshtein("PAINT", "PXINTZ", 1)); // cutoff returns maxDist + 1
        }
    }
}
