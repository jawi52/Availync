
using Availync.Engine.Indexing.Autocomplete;
using Xunit;
using Xunit.Abstractions;

namespace Availync.Tests.Indexing
{
    public class TrieAutocompleteDemoTests
    {
        private readonly ITestOutputHelper _output;

        public TrieAutocompleteDemoTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void DisplayAutocompleteSuggestions()
        {
            var trie = new TrieAutocomplete(loadInitialServices: true);

            string[] prefixes =
            {
                "Elec",
                "Plu",
                "AC",
                "Home",
                "xyz",
                ""
            };

            foreach (string prefix in prefixes)
            {
                _output.WriteLine($"Search prefix: '{prefix}'");

                var suggestions = trie.Suggest(prefix);

                if (suggestions.Count == 0)
                {
                    _output.WriteLine("  No suggestions found.");
                }

                foreach (string suggestion in suggestions)
                {
                    _output.WriteLine($"  -> {suggestion}");
                }

                _output.WriteLine("--------------------------------");
            }
        }
    }
}
