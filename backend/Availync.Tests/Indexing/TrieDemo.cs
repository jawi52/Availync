using Availync.Engine.Indexing.Autocomplete;

var trie = new TrieAutocomplete(loadInitialServices: true);

Console.WriteLine("Availync Service Autocomplete");
Console.WriteLine("Type a prefix (or 'exit' to quit).");

while (true)
{
    Console.Write("\nSearch: ");
    string? input = Console.ReadLine();

    if (input?.Trim().ToLower() == "exit")
        break;

    var suggestions = trie.Suggest(input ?? "");

    Console.WriteLine("Suggestions:");

    foreach (var suggestion in suggestions)
    {
        Console.WriteLine($" - {suggestion}");
    }
}
