using CommunityToolkit.Mvvm.ComponentModel;

namespace Workspace.ViewModels;

/// <summary>Base for every ViewModel. Views are resolved by ViewModel type (see ViewLocator in Workspace.UI).</summary>
public abstract class ViewModelBase : ObservableObject;
