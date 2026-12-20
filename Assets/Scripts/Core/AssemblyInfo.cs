using System.Runtime.CompilerServices;

// The tests step a thrown body's path by hand (Disturbance.Track): FixedUpdate doesn't run in edit mode.
[assembly: InternalsVisibleTo("Ruby.Tests.EditMode")]
