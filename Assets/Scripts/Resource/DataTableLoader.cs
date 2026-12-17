using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GameFramework;
using GameFramework.DataTable;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Resource
{
    internal static class DataTableLoader<T> where T : class, IDataRow, new()
    {
        private static readonly Dictionary<DataTableComponent, Task<IDataTable<T>>> Pending = new();

        public static async Task<IDataTable<T>> LoadAsync(DataTableComponent component, string assetName,
            CancellationToken cancellation, double timeoutSeconds = 30)
        {
            if (component == null) throw new InvalidOperationException("GF DataTable 组件尚未初始化。");
            cancellation.ThrowIfCancellationRequested();
            if (!Pending.TryGetValue(component, out var load))
            {
                if (component.HasDataTable<T>()) return component.GetDataTable<T>();
                var completion = new TaskCompletionSource<IDataTable<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
                load = completion.Task;
                Pending.Add(component, load);
                _ = ReadAsync(component, assetName, completion, Math.Max(30, timeoutSeconds));
            }

            var deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
            while (!load.IsCompleted)
            {
                if (Time.realtimeSinceStartupAsDouble >= deadline) throw new TimeoutException($"读取数据表 {assetName} 超时。");
                await Awaitable.NextFrameAsync(cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            return await load;
        }

        private static async Task ReadAsync(DataTableComponent component, string assetName,
            TaskCompletionSource<IDataTable<T>> completion, double timeoutSeconds)
        {
            IDataTable<T> table = null;
            var loaded = false;
            try
            {
                table = component.CreateDataTable<T>();
                var data = (DataTableBase)table;
                var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Success(object sender, ReadDataSuccessEventArgs e) => result.TrySetResult(null);
                void Failure(object sender, ReadDataFailureEventArgs e) => result.TrySetResult(e.ErrorMessage ?? "未知错误");
                data.ReadDataSuccess += Success;
                data.ReadDataFailure += Failure;
                try
                {
                    var destroyed = component.destroyCancellationToken;
                    var deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
                    data.ReadData(assetName);
                    while (!result.Task.IsCompleted)
                    {
                        if (Time.realtimeSinceStartupAsDouble >= deadline)
                            throw new TimeoutException($"GF 数据表 {assetName} 未返回加载结果。");
                        await Awaitable.NextFrameAsync(destroyed);
                    }
                    var error = await result.Task;
                    if (error != null) throw new InvalidOperationException($"无法读取 {assetName}：{error}");
                    loaded = true;
                    completion.TrySetResult(table);
                }
                finally
                {
                    data.ReadDataSuccess -= Success;
                    data.ReadDataFailure -= Failure;
                }
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
                // Every caller may have left while GF was still loading the resource.
                _ = completion.Task.Exception;
            }
            finally
            {
                if (!loaded && table != null && component != null) component.DestroyDataTable(table);
                Pending.Remove(component);
            }
        }
    }
}
