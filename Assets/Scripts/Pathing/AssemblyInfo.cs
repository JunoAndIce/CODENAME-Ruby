using System.Runtime.CompilerServices;

// The EditMode tests bake a floor by hand (PathGrid.Bake): Start doesn't run in edit mode.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
