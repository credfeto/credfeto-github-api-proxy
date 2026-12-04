using System;
using System.Collections.Generic;
using System.Linq;
using GraphQLParser;
using GraphQLParser.AST;
using GraphQLParser.Exceptions;

namespace Credfeto.GitHub.Api.Proxy.Policy;

internal static class GraphQLMutationParser
{
    // A finite depth makes the parser throw on hostile nesting instead of overflowing the stack,
    // which .NET cannot catch and which would take the whole process down.
    private const int MAX_DEPTH = 128;

    private static readonly ParserOptions Options = new() { Ignore = IgnoreOptions.All, MaxDepth = MAX_DEPTH };

    public static bool ContainsOnlyQueries(GraphQLDocument document)
    {
        return document
            .Definitions.OfType<GraphQLOperationDefinition>()
            .All(operation => operation.Operation == OperationType.Query);
    }

    // Null when the document does not parse, so the caller can apply its own fallback.
    public static GraphQLDocument? TryParse(string query)
    {
        try
        {
            GraphQLDocument document = Parser.Parse(source: query, options: Options);

            // graphql-js rejects a document with no definitions, whereas this parser accepts it.
            return document.Definitions.Count == 0 ? null : document;
        }
        catch (GraphQLParserException)
        {
            return null;
        }
    }

    // Every mutation operation is inspected, not only the one operationName selects,
    // so a harmless leading operation cannot hide a later blocked one.
    public static IReadOnlyList<GraphQLField> CollectMutationRootFields(GraphQLDocument document)
    {
        return
        [
            .. EnumerateFields(
                selectionSets: document
                    .Definitions.OfType<GraphQLOperationDefinition>()
                    .Where(operation => operation.Operation == OperationType.Mutation)
                    .Select(operation => operation.SelectionSet),
                fragments: GetFragments(document),
                includeNestedFields: false
            ),
        ];
    }

    // Every field in the selection sets, looking through inline fragments. A spread is followed only when its fragment
    // is in fragments, and a field's own selections are visited only when includeNestedFields is set.
    // Iterative rather than recursive: a long chain of fragment spreads is not bounded by the parser's depth limit.
    public static IEnumerable<GraphQLField> EnumerateFields(
        IEnumerable<GraphQLSelectionSet> selectionSets,
        IReadOnlyDictionary<string, GraphQLFragmentDefinition> fragments,
        bool includeNestedFields
    )
    {
        Stack<GraphQLSelectionSet> pending = new(selectionSets);
        HashSet<string> visitedFragments = [with(StringComparer.Ordinal)];

        while (pending.TryPop(out GraphQLSelectionSet? selectionSet))
        {
            foreach (ASTNode selection in selectionSet.Selections)
            {
                if (selection is GraphQLField field)
                {
                    yield return field;

                    if (includeNestedFields && field.SelectionSet is { } fieldSelections)
                    {
                        pending.Push(fieldSelections);
                    }
                }
                else if (selection is GraphQLInlineFragment inlineFragment)
                {
                    pending.Push(inlineFragment.SelectionSet);
                }
                else if (
                    selection is GraphQLFragmentSpread spread
                    && fragments.TryGetValue(
                        key: spread.FragmentName.Name.StringValue,
                        out GraphQLFragmentDefinition? fragment
                    )
                    // A fragment cycle is invalid GraphQL, but guard anyway so a hostile document cannot loop forever.
                    && visitedFragments.Add(spread.FragmentName.Name.StringValue)
                )
                {
                    pending.Push(fragment.SelectionSet);
                }
            }
        }
    }

    private static IReadOnlyDictionary<string, GraphQLFragmentDefinition> GetFragments(GraphQLDocument document)
    {
        // A later definition of the same fragment name replaces an earlier one, as in the JavaScript original.
        return document
            .Definitions.OfType<GraphQLFragmentDefinition>()
            .GroupBy(keySelector: fragment => fragment.FragmentName.Name.StringValue, comparer: StringComparer.Ordinal)
            .ToDictionary(
                keySelector: group => group.Key,
                elementSelector: group => group.Last(),
                comparer: StringComparer.Ordinal
            );
    }
}
