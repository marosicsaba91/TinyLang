using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Tiny.Compiler.Tests")]

// The core is engine-free, so it doesn't use Unity's [AutoStaticsCleanup] / [NoAutoStaticsCleanup].
// Its only static fields are constants and the shared language and tuple-shape caches, which stay
// valid across Unity play sessions, so Unity's static-state analyzer has nothing to reset here.
[assembly: SuppressMessage("Unity", "UAL0010", Scope = "module", Justification = "Engine-free core: statics are constants and stateless caches")]
[assembly: SuppressMessage("Unity", "UAL0013", Scope = "module", Justification = "Engine-free core: statics are constants and stateless caches")]
