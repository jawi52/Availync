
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
    }
}
