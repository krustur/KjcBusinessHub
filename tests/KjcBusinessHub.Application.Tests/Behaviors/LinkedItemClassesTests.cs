using KjcBusinessHub.Application.Entities;
using KjcBusinessHub.UI.Behaviors;

namespace KjcBusinessHub.Application.Tests.Behaviors;

public class LinkedItemClassesTests
{
    [Fact]
    public void Section_start_is_each_linked_item_that_follows_an_unlinked_one()
    {
        var items = new List<object>
        {
            Transaction(linked: false),
            Transaction(linked: true),
            Transaction(linked: true),
            Document(linked: false),
            Document(linked: true),
        };

        var sectionStarts = Enumerable.Range(0, items.Count)
            .Where(index => LinkedItemClasses.IsLinkedSectionStart(items, index))
            .ToArray();

        Assert.Equal([1, 4], sectionStarts);
    }

    [Fact]
    public void Section_start_includes_a_linked_item_at_the_top_of_the_list()
    {
        var items = new List<object> { Document(linked: true), Document(linked: true) };

        Assert.True(LinkedItemClasses.IsLinkedSectionStart(items, 0));
        Assert.False(LinkedItemClasses.IsLinkedSectionStart(items, 1));
    }

    [Fact]
    public void Out_of_range_indexes_and_unknown_items_are_never_section_starts()
    {
        var items = new List<object> { "not an entity" };

        Assert.False(LinkedItemClasses.IsLinkedSectionStart(items, 0));
        Assert.False(LinkedItemClasses.IsLinkedSectionStart(items, -1));
        Assert.False(LinkedItemClasses.IsLinkedSectionStart(items, 1));
    }

    private static Transaction Transaction(bool linked)
    {
        var transaction = new Transaction { Id = Guid.NewGuid() };
        if (linked)
        {
            transaction.SourceDocuments.Add(new SourceDocument { Id = Guid.NewGuid() });
        }

        return transaction;
    }

    private static SourceDocument Document(bool linked)
    {
        var document = new SourceDocument { Id = Guid.NewGuid() };
        if (linked)
        {
            document.Transactions.Add(new Transaction { Id = Guid.NewGuid() });
        }

        return document;
    }
}
