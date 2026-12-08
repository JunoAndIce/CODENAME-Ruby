using System.Runtime.CompilerServices;

// The EditMode tests step the tether and the whip by hand: FixedUpdate doesn't run in edit mode.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
