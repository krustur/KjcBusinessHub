using System.Collections;
using Avalonia;
using Avalonia.Controls;
using KjcBusinessHub.Application.Entities;

namespace KjcBusinessHub.UI.Behaviors;

/// <summary>
/// Tags <see cref="ListBoxItem"/> containers with style classes describing the linked state of
/// their item, so XAML styles can highlight linked rows and draw a separator where a run of
/// linked items begins:
/// <list type="bullet">
///   <item><c>linked</c> — the item is linked.</item>
///   <item><c>linked-section-start</c> — the item is linked and the previous item is not.</item>
/// </list>
/// Enable with <c>behaviors:LinkedItemClasses.IsEnabled="True"</c> on a <see cref="ListBox"/>
/// whose items are <see cref="Transaction"/> or <see cref="SourceDocument"/>.
/// </summary>
public static class LinkedItemClasses
{
    public const string LinkedClass = "linked";
    public const string SectionStartClass = "linked-section-start";

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("IsEnabled", typeof(LinkedItemClasses));

    static LinkedItemClasses()
    {
        IsEnabledProperty.Changed.AddClassHandler<ListBox>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ListBox listBox) => listBox.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ListBox listBox, bool value) => listBox.SetValue(IsEnabledProperty, value);

    public static bool IsLinked(object? item) => item switch
    {
        Transaction transaction => transaction.IsLinked,
        SourceDocument document => document.IsLinked,
        _ => false,
    };

    public static bool IsLinkedSectionStart(IList items, int index) =>
        index >= 0 &&
        index < items.Count &&
        IsLinked(items[index]) &&
        (index == 0 || !IsLinked(items[index - 1]));

    private static void OnIsEnabledChanged(ListBox listBox, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.GetNewValue<bool>())
        {
            listBox.ContainerPrepared += OnContainerPrepared;
            listBox.ContainerIndexChanged += OnContainerIndexChanged;
            listBox.ContainerClearing += OnContainerClearing;
        }
        else
        {
            listBox.ContainerPrepared -= OnContainerPrepared;
            listBox.ContainerIndexChanged -= OnContainerIndexChanged;
            listBox.ContainerClearing -= OnContainerClearing;
        }
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is ItemsControl itemsControl)
        {
            Apply(itemsControl, e.Container, e.Index);
        }
    }

    private static void OnContainerIndexChanged(object? sender, ContainerIndexChangedEventArgs e)
    {
        if (sender is ItemsControl itemsControl)
        {
            Apply(itemsControl, e.Container, e.NewIndex);
        }
    }

    private static void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        e.Container.Classes.Set(LinkedClass, false);
        e.Container.Classes.Set(SectionStartClass, false);
    }

    private static void Apply(ItemsControl itemsControl, Control container, int index)
    {
        var items = itemsControl.Items;
        if (index < 0 || index >= items.Count)
        {
            return;
        }

        container.Classes.Set(LinkedClass, IsLinked(items[index]));
        container.Classes.Set(SectionStartClass, IsLinkedSectionStart(items, index));
    }
}
