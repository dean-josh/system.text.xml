using Microsoft.VisualStudio.TestTools.UnitTesting;

// Test classes run in parallel; tests within a class run one after another (the same scheduling xUnit used).
[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]
