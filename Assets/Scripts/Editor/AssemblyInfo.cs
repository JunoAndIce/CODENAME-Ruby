using System.Runtime.CompilerServices;

// The EditMode tests build levels and check them through the level editor's internal steps, with a plan, a root and a
// grid of their own, so they never touch the open scene's level.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
