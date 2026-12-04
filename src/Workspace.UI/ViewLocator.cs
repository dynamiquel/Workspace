using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Workspace.ViewModels;

namespace Workspace.UI;

public sealed record ViewRegistration(Type ViewModelType, Func<Control> CreateView);

/// <summary>Builds the registered View for any ViewModel placed in a content or items control.</summary>
public sealed class ViewLocator(IEnumerable<ViewRegistration> registrations) : IDataTemplate
{
    private readonly Dictionary<Type, Func<Control>> _factories = registrations.ToDictionary(r => r.ViewModelType, r => r.CreateView);

    public bool Match(object? data) => data is ViewModelBase;

    public Control? Build(object? param)
    {
        if (param is null)
        {
            return null;
        }

        return _factories.TryGetValue(param.GetType(), out var create)
            ? create()
            : new TextBlock { Text = $"No view registered for {param.GetType().Name}. Call AddView<,>() in UiServiceCollectionExtensions." };
    }
}
