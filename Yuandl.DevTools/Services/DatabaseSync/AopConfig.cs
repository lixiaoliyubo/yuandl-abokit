using SqlSugar;
using Yuandl.Common.Helper;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// SqlSugar AOP 配置（SQL 日志、跨库函数改写、行级数据填充）。
/// </summary>
/// <remarks>
/// <para>
/// 搬运自旧工程 <c>E:\开发工具集\Yuandl.Extensions\SqlSugar\AopConfig.cs</c>。
/// 只有 <see cref="DatabaseSyncService.CreateSqlSugarClient"/> 使用（旧工程该文件是全局共用，
/// 但新宿主目前仅数据库同步需要），故就近放在本目录，不单独建工程。
/// </para>
/// <para>
/// <b>迁移差异（已登记）</b>：
/// </para>
/// <list type="bullet">
///   <item>旧版用 <c>LogFactory.CreateLogger&lt;AopConfig&gt;()</c>（NLog 链），
///         改为 <see cref="DbSyncLog"/>（写 Debug 输出）；</item>
///   <item>删掉了旧版从未被调用的私有方法 <c>ExtractTableName</c>（死代码）与几条纯注释。</item>
/// </list>
/// <para>
/// <b>行为敏感部分原样保留</b>：<c>OnExecutingChangeSql</c> 按 DbType 改写
/// <c>getdate()</c> / <c>now()</c> 的规则（跨库同步时同一条 SQL 要在两端都能跑）。
/// </para>
/// </remarks>
public class AopConfig
{
    /// <summary>
    /// 为 SqlSugar 客户端挂上 AOP 处理链。
    /// </summary>
    /// <param name="db">要配置的 SqlSugar 客户端。</param>
    public static void SetDbAop(SqlSugarClient db)
    {
        db.Aop.OnLogExecuted = (sql, pars) =>//SQL执行完
        {
            //执行时间超过1秒
            if (db.Ado.SqlExecutionTime.TotalSeconds > 1)
            {
                //代码CS文件名
                var fileName = db.Ado.SqlStackTrace.FirstFileName;
                //代码行数
                var fileLine = db.Ado.SqlStackTrace.FirstLine;
                //方法名
                var FirstMethodName = db.Ado.SqlStackTrace.FirstMethodName;
                //db.Ado.SqlStackTrace.MyStackTraceList[1].xxx 获取上层方法的信息
            }
            //执行完了可以输出SQL执行时间 (OnLogExecutedDelegate)
        };
        db.Aop.OnLogExecuting = (sql, pars) => //SQL执行前
        {
            sql = GetSqlString(sql, pars);
            DbSyncLog.Debug(sql);
        };
        db.Aop.OnError = (ex) =>//SQL报错
        {
            string sql = GetSqlString(ex.Sql, (SugarParameter[])ex.Parametres);
            DbSyncLog.Error($"SQL报错：{ex.Message}{Environment.NewLine}{sql}{Environment.NewLine}");
        };
        db.Aop.OnExecutingChangeSql = (sql, pars) => //可以修改SQL和参数的值
        {
            switch (db.CurrentConnectionConfig.DbType)
            {
                case DbType.MySql:
                    sql = sql.Replace("getdate()", "now()");
                    break;
                case DbType.SqlServer:
                    sql = sql.Replace("now()", "getdate()");
                    break;
                case DbType.Sqlite:
                    sql = sql.Replace("now()", "DATETIME('now')");
                    break;
                case DbType.Oracle:
                    sql = sql.Replace("now()", "SYSDATE");
                    break;
                default:
                    break;
            }
            return new KeyValuePair<string, SugarParameter[]>(sql, pars);
        };
        db.Aop.OnDiffLogEvent = it =>
        {
            //操作前记录  包含： 字段描述 列名 值 表名 表描述
            var editBeforeData = it.BeforeData;//插入Before为null，之前还没进库
                                               //操作后记录   包含： 字段描述 列名 值  表名 表描述
            var editAfterData = it.AfterData;
            var sql = it.Sql;
            var parameter = it.Parameters;
            var data = it.BusinessData;//这边会显示你传进来的对象
            var time = it.Time;
            var diffType = it.DiffType;//enum insert 、update and delete
            //Write logic
        };
        db.Aop.DataExecuting = (oldValue, entityInfo) =>
        {
            /*** 删除生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.DeleteByObject)
            {
                //entityInfo.EntityValue 拿到所有实体对象
            }

            /*** 插入生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.InsertByObject)
            {
                // 主键(long类型)且没有值的---赋值雪花id
                if (entityInfo.EntityColumnInfo.IsPrimarykey && entityInfo.EntityColumnInfo.PropertyInfo.PropertyType == typeof(long))
                {
                    var id = entityInfo.EntityColumnInfo.PropertyInfo.GetValue(entityInfo.EntityValue);
                    if (id == null || (long)id == 0)
                        entityInfo.SetValue(SnowFlakeSingle.Instance.NextId());
                }
                if (entityInfo.PropertyName == "b_id")
                {
                    var b_id = entityInfo.EntityColumnInfo.PropertyInfo.GetValue(entityInfo.EntityValue);
                    if (b_id == null || b_id.ToString()!.Length == 0)
                        entityInfo.SetValue(Guid.NewGuid().ToString());
                }
                if (entityInfo.PropertyName == "create_time")
                {
                    entityInfo.SetValue(DateTime.Now);
                }
            }
            /*** 更新生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.UpdateByObject)
            {
                if (entityInfo.PropertyName == "modify_time")
                    entityInfo.SetValue(DateTime.Now);
            }
            if (entityInfo.PropertyName == "ver")
                entityInfo.SetValue(new Random().Next(111111111, 999999999));

            /*** 行级别事件 ：更新一条记录只进一次 ***/
            if (entityInfo.EntityColumnInfo.IsPrimarykey)
            {
                //entityInfo.EntityValue 拿到单条实体对象
            }
        };
    }

    private static string GetSqlString(string sql, SugarParameter[] pars)
    {
        if (pars != null)
        {
            foreach (var it in pars)
            {
                if (it.DbType == System.Data.DbType.String || it.DbType == System.Data.DbType.Date || it.DbType == System.Data.DbType.DateTime || it.DbType == System.Data.DbType.DateTime2)
                {
                    sql = sql.Replace(it.ParameterName, "'" + it.Value?.ObjToString() + "'");
                }
                else
                {
                    sql = sql.Replace(it.ParameterName, it.Value?.ObjToString());
                }
            }
        }
        return sql;
    }
}
