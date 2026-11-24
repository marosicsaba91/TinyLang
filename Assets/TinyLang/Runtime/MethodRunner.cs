using System.Collections.Generic;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    public sealed class MethodResult
    {
        public ExecutionStatus Status;
        /// <summary>The [Out] values by position. On failure: their values at the moment of the error.</summary>
        public object[] Outputs;
        public RuntimeError Error;
        public int Steps;

        public bool Succeeded => Status == ExecutionStatus.Finished;
    }

    /// <summary>Runs a TinyMethod to completion in one call.</summary>
    public static class MethodRunner
    {
        /// <summary>Runs on a fresh <see cref="Execution"/>.</summary>
        public static MethodResult Run(CompiledScript script, IReadOnlyList<object> inputs = null, ExecutionOptions options = null) =>
            Run(new Execution(script, options), inputs);

        /// <summary>Restarts <paramref name="execution"/> (its state is replaced) and runs it to the end.</summary>
        public static MethodResult Run(Execution execution, IReadOnlyList<object> inputs = null)
        {
            execution.Start(inputs);
            execution.RunToEnd();
            return new MethodResult
            {
                Status = execution.Status,
                Outputs = execution.GetOutputs(),
                Error = execution.Error,
                Steps = execution.StepCount,
            };
        }
    }
}
