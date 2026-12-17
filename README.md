# KeyencePlcClient

`KeyencePlcClient` 是面向 Windows 的 C# 类库，通过基恩士 HostLink V3.03 SDK，经 TCP 读写 KV-X PLC 的命名变量。类库以 .NET Framework 4.0 和 C# 4 为目标，提供 x86、x64 两种构建配置。程序集名为 `KeyencePlcClient.dll`，命名空间为 `Keyence.Kv`。

## 在 HMI 项目中引用

### 第一步　选择一种引用方式

- **项目引用。** 如果要和 HMI 一起编译类库，在 HMI 的 Visual Studio 解决方案中通过「添加 → 现有项目」加入 [KeyencePlcClient.csproj](KeyencePlcClient.csproj)，再在 HMI 项目中添加对它的项目引用。用「配置管理器」把 HMI 和类库都设为同一个平台，例如 `x86`。
- **DLL 引用。** 如果 HMI 只使用编译好的类库，先打开 [KeyencePlcClient.sln](KeyencePlcClient.sln)，按 HMI 运行位数选择 `Release | x86` 或 `Release | x64` 构建。再从对应的 `bin/x86/Release/` 或 `bin/x64/Release/` 目录中，将 `KeyencePlcClient.dll` 添加为 HMI 的程序集引用。

### 第二步　部署原生 DLL（两种方式都必做）

将与 HMI 进程位数匹配的 [x86](native/x86/KvHostLinkBase.dll) 或 [x64](native/x64/KvHostLinkBase.dll) 版 `KvHostLinkBase.dll` 放到 HMI 的 EXE 同一目录。类库构建会将原生 DLL 复制到类库输出目录。要让它随 HMI 一起发布，可把文件加入 HMI 项目，将生成操作设为「内容」，将「复制到输出目录」设为「较新时复制」，也可以由安装程序放到 EXE 旁。一个输出目录只放一种位数的 DLL。

## 基本用法

将示例 IPv4 地址、端口和变量名替换为 KV STUDIO 工程中的实际配置。`Hmi_TestValue` 用来示例一个 PLC `INT` 标量，`Hmi_Ready` 用来示例一个 `BOOL` 标量。示例默认执行读取。

```csharp
using System;
using System.Collections;
using Keyence.Kv;

internal static class Program
{
    private static void Main()
    {
        using (var plc = new KeyencePlcClient
        {
            PeerAddress = "192.168.0.10",
            Port = 8500,
            ReceiveTimeLimit = 3000
        })
        {
            try
            {
                plc.Active = true;

                KeyenceVariableInfo info = plc.GetVariableInfo("Hmi_TestValue");
                Console.WriteLine("{0}: {1}, {2} byte(s)",
                    info.Name, info.DataType, info.ByteSize);

                short value = (short)plc.ReadVariable("Hmi_TestValue");
                Console.WriteLine("Test value = {0}", value);

                Hashtable values = plc.ReadVariableMultiple(
                    new[] { "Hmi_TestValue", "Hmi_Ready" });
                Console.WriteLine("Ready = {0}", (bool)values["Hmi_Ready"]);

                // 确认该变量可写并允许用于测试后，才启用写入：
                // plc.WriteVariable("Hmi_TestValue", (short)123);
            }
            catch (KeyenceBatchReadException ex)
            {
                foreach (DictionaryEntry entry in ex.Values)
                    Console.WriteLine("{0} = {1}", entry.Key, entry.Value);
                foreach (var entry in ex.Errors)
                    Console.Error.WriteLine("{0}: {1}", entry.Key, entry.Value.Message);
            }
            catch (KeyenceCommunicationException ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
        }
    }
}
```

## 属性

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `PeerAddress` | `string` | PLC 的点分十进制 IPv4 地址，连接前必填。 |
| `Port` | `int` | PLC 的 TCP 端口，范围 1–65535，默认 `8500`。 |
| `ReceiveTimeLimit` | `int` | SDK 连接和通信超时，单位为毫秒，默认 `3000`，须大于 0。 |
| `PlcEncoding` | `Encoding` | PLC 字符串编码，默认 Windows 代码页 936。根据 PLC 工程设置。 |
| `Active` | `bool` | 设为 `true` 时连接，设为 `false` 时断开。读取时等同于 `IsConnected`。 |
| `IsConnected` | `bool` | 只读。表示客户端当前是否持有连接句柄，读取属性时不会向 PLC 探测。 |

`PeerAddress`、`Port`、`ReceiveTimeLimit` 和 `PlcEncoding` 都要在断开连接时设置。

## 方法

| 方法 | 返回值 | 说明 |
| --- | --- | --- |
| `ReadVariable(string name)` | `object` | 读取一个命名变量。基本类型只有一个元素时返回标量，多个元素时返回对应类型的一维数组。整个结构体以 `byte[]` 返回。 |
| `ReadArray(string name)` | `Array` | 按 PLC 元素顺序读取基本类型。同一变量即使只有一个元素，也返回数组。 |
| `ReadVariableMultiple(string[] names)` | `Hashtable` | 批量读取变量，以变量名为键，值的类型与 `ReadVariable` 一致。逐项失败时，批次异常会保留已读到的值。 |
| `GetVariableInfo(string name)` | `KeyenceVariableInfo` | 查询变量名、数据类型、元素数、原始字节数及字符串容量。 |
| `WriteVariable(string name, object value)` | `void` | 写入标量或元素数相符的一维数组。整体写结构体时传入长度符合 `ByteSize` 的 `byte[]`。 |
| `ReadRawData(string name)` | `byte[]` | 读取 SDK 返回的原始字节，用于按 PLC 数据布局自行解析。 |
| `WriteRawData(string name, byte[] data)` | `void` | 写入原始字节，数据长度必须等于 `ByteSize`。调用方负责字节布局和值的含义。 |
| `Dispose()` | `void` | 释放连接和读取缓存。建议用 `using` 管理客户端生命周期。 |

`KeyenceVariableInfo` 的只读属性包括 `Name`、`DataType`（`KeyenceDataType`）、`ElementCount`、`ByteSize` 和 `StringCapacity`。`ElementCount` 对标量与单元素数组都返回 1。`StringCapacity` 是 SDK 返回的字符串容量，其他类型为 0。

### PLC 类型与 C# 类型

| PLC 类型 | C# 读取类型 |
| --- | --- |
| `BOOL` | `bool` |
| `INT` / `UINT` | `short` / `ushort` |
| `DINT` / `UDINT` | `int` / `uint` |
| `REAL` / `LREAL` | `float` / `double` |
| 单个 `STRING` | `string`，通过 `ReadArray` 读取时为单元素 `string[]` |
| `STRUCT` | `ReadVariable` 返回 `byte[]` |
| `TIMER`、`COUNTER`、`TIME`、`STRING` 数组等 | 使用 `ReadRawData`，按 PLC 数据布局自行解析。 |

## 注意事项

- **PLC 连接。** 确认 HMI 能访问 PLC 对应的 IPv4 地址和 TCP 端口，并核对 PLC 工程中的变量名、成员路径及写入权限。发生断线或超时后，处理通信异常，并在连接失效时重新设 `Active = true`。
- **HMI 轮询。** 读写是同步调用，同一客户端实例内串行执行。WinForms 或 WPF 应在后台执行周期通信，再将结果派发到界面线程。周期读取多个点位时，可复用一个客户端并用 `ReadVariableMultiple` 批读。
- **类型与长度。** `BOOL` 写入使用 `bool`。整数写入必须在目标 PLC 类型的范围内且没有小数。一维数组的元素数必须与 PLC 变量一致。需要保留单元素数组形态时用 `ReadArray`。
- **字符串。** 按实际 PLC 工程选择 `PlcEncoding`。字符串容量按编码后的字节数校验。写入值不能含内嵌 NUL（`\0`），超长或无法按所选编码转换时会报错。
- **异常处理。** `KeyenceCommunicationException` 提供 `Operation`、`VariableName`、`PeerAddress`、`Port` 和可空的 `NativeErrorCode`。先捕获派生的 `KeyenceBatchReadException`，可通过 `Values` 和 `Errors` 分别取得已读结果和逐项错误。参数、类型和长度错误也可能直接抛出 .NET 异常。
- **写入结果未知。** 若 `WriteOutcomeUnknown` 为 `true`，PLC 可能已经收到该次写入。先恢复连接，读回目标变量或检查 PLC 的确认信号，再判断是否重试。
- **DLL 加载失败。** 如果 `Operation` 为 `LoadNative`，检查 HMI 进程位数是否与 V3.03 `KvHostLinkBase.dll` 一致，以及 DLL 是否位于 EXE 旁。如果文件已在该目录，再检查对应位数的 Microsoft Visual C++ v14 运行库及其他原生依赖。
