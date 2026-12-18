using System.Diagnostics.CodeAnalysis;

// The core is engine-free, so it doesn't use Unity's [AutoStaticsCleanup] / [NoAutoStaticsCleanup].
// Its only static fields are constants (built-in types, keyword tables), so Unity's static-state
// analyzer has nothing to reset here.
[assembly: SuppressMessage("Unity", "UAL0010", Scope = "module", Justification = "Engine-free core: statics are constants")]
[assembly: SuppressMessage("Unity", "UAL0013", Scope = "module", Justification = "Engine-free core: statics are constants")]
