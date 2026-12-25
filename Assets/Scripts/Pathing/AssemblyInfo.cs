using System.Runtime.CompilerServices;

// The EditMode tests bake a floor by hand (PathGrid.Bake) and read the step caches the floods use.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
