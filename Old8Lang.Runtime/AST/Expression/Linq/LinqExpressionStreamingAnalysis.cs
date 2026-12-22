namespace Old8Lang.AST.Expression.Linq;

/// <summary>
/// LINQ 查询能否走流式 IL 生成的判定。
/// </summary>
/// <remarks>
/// 该判定同时被 IL 后端（生成流式代码）与 Runtime 的类型推断使用，因此保留在共享层；
/// 具体 IL 生成由 IL 后端消费该判定并发射流式代码。
/// </remarks>
internal static class LinqExpressionStreamingAnalysis
{
    extension(LinqExpression node)
    {
        /// <summary>
        /// 仅由 let/where 子句与 select 终止子句组成、且没有 continuation 的查询可流式生成。
        /// </summary>
        internal bool CanGenerateStreamingQuery() =>
            node.Continuation is null && node.TerminationClause is SelectClause &&
            node.BodyClauses.Take(node.BodyClauses.LastOrDefault() is OrderByClause
                    ? node.BodyClauses.Count - 1
                    : node.BodyClauses.Count)
                .All(clause => clause is LetClause or WhereClause);
    }
}
