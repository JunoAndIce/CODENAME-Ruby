using System.Runtime.CompilerServices;

// Start doesn't run in edit mode, so these bake a floor by hand (PathGrid.Bake): the EditMode tests, and the level editor
// to check a level while it's being drawn.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
[assembly: InternalsVisibleTo("Ruby.Game.Editor")]
