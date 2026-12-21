# 58　HTTP 查询映射与声明式命令设计评审稿

[维护索引](../README.md) · [任务与验收](../planning/06-单人开发计划与里程碑.md)

> 本文保存设计依据和试验结论。已交付的接口以[执行指南](91-报表执行与文件快照使用指南.md)与产品测试为准。

**建议采用独立的 XML 映射文件 `.httpx`，沿用 Zongsoft.Data 的 `schema → container → command` 组织方式。每个 command 对应一份不可变的 `HttpQueryDriver.Mapping`，同时产生 QueryDescriptor 与执行所需的物理映射。** 报表沿用 `QueryRequest.Command` 或 Shared，设计器只接触获准的逻辑形参与结果结构。首版无需修改报表文件格式、Zongsoft.Data 或公共查询驱动接口。

| 评审材料 | 用途 |
|---|---|
| [Forums.httpx](../evaluation/http/Forums.httpx) | 沿用第 57 稿真实存在的 Discussions 论坛列表入口，展示根数组、站点检查及实时读取 |
| [Targets.httpx](../evaluation/http/Targets.httpx) 和 [targets.rptj](../evaluation/http/targets.rptj) | 构造的门店目标接口，展示参数绑定、嵌套记录、金额和固定版本。报表可由现有读取器读取 |
| [httpx.xsd](../evaluation/http/httpx.xsd) | 评审语法的结构约束，可供 XML 编辑器联想和离线检查 |
| [MappingChecks.cs](../evaluation/http/MappingChecks.cs) | 独立实验，复用现有 Reporting 类型核对文件、描述、绑定和拒绝场景 |

本稿设计部署端的声明格式。样例和检查程序可运行，产品中尚未加入 Mapping 解析器、发布目录或 HTTP 驱动。

## 1　从一条声明式命令开始

数据管理员希望把门店每日目标发布为 `Sales.Targets.Daily`。调用者传统计日和区域，还可以映射渠道。下游要求参数名 day、area、channel，每次请求使用相同版本，正文的记录在 result 对象的 items 数组内。

```xml
<?xml version="1.0" encoding="utf-8" ?>
<!-- Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License. -->
<schema xmlns="http://schemas.zongsoft.com/reporting/http">
	<!-- 设计用接口。请求和响应字段均为本样例约定。 -->
	<container name="Sales.Targets">
		<command name="Daily">
			<parameter name="date" type="date" />
			<parameter name="channel" type="string" length="16" canOmit="true" />
			<parameter name="region" type="string" length="64" />
			<request method="GET" path="v1/daily-targets">
				<query name="area" parameter="region" />
				<query name="day" parameter="date" />
				<query name="channel" parameter="channel" />
				<query name="sort" value="storeId" />
			</request>
			<response records="/result/items">
				<column name="storeId" label="门店编号" path="/store/id" type="int64" role="dimension" />
				<column name="target" label="目标金额" path="/amount" type="decimal" precision="18" scale="2" role="measure" />
				<key>
					<member name="storeId" />
				</key>
			</response>
			<pagination type="zongsoft" size="50" />
			<consistency mode="fixed" requestHeader="X-Result-Version" responseHeader="X-Result-Version" />
			<limits maxPages="40" maxRequests="42" />
		</command>
	</container>
</schema>
```

报表作者在 [targets.rptj](../evaluation/http/targets.rptj) 中只需选择这个命令并绑定两个参数。以下为数据集的 binding 片段。

```json
{
  "query": {
    "sourceName": "sales",
    "request": { "command": { "name": "Sales.Targets.Daily", "resultIndex": 0 } },
    "arguments": [
      { "name": "region", "parameterName": "area" },
      { "name": "date", "parameterName": "businessDay" }
    ]
  }
}
```

`sales` 是报表本地名，通过 `catalog/sales` 和 driver `http` 指向批准的来源。命令名只在已经解析出的来源、修订与准入范围内查找。此处有三套名称，故意把参数声明顺序、报表映射顺序和请求写出顺序安排得不同。

| 报表参数 | 公开命令形参 | 物理请求成员 | 在样例中的结果 |
|---|---|---|---|
| businessDay | date，声明序号 0 | day | 2026-12-16 |
| 无映射 | channel，声明序号 1 | channel | 整个查询项省略 |
| area | region，声明序号 2 | area | 业务值经过一次编码 |
| 无 | 无 | sort | 固定值 storeId |
| 无 | 无 | page | 由分页协议生成 |

把区域设为 `A & B/1+%`，实验得到第一条相对请求。

```text
GET v1/daily-targets?area=A%20%26%20B%2F1%2B%25&day=2026-12-16&sort=storeId&page=1%7C50
```

这里展示相对于受信服务根地址的路径及查询串。实际发包由客户端将其与已批准的根地址组合。响应示例采用本稿约定的虚构业务接口。

```http
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
X-Pagination: 1/1(1)
X-Result-Version: R7

{"result":{"items":[{"amount":123.45,"store":{"id":17}}]}}
```

先进入 `/result/items` 数组。每项按 `/store/id` 和 `/amount` 映射为 `[17L, 123.45m]`。JSON 中金额先出现，输出仍以 column 声明顺序为准。门店编号参与递增校验。若只有这一页，通过末尾验证后可提供 `EndInfo(1, "R7", null)`。实际完成必须等待第 56 稿的终结条件。

## 2　哪些沿用 Zongsoft.Data，哪些由 HTTP 驱动独立处理

### 2.1　框架源码对照

| 已有设计 | 本稿采用的部分 | HTTP 场景的调整 |
|---|---|---|
| [Discussions.mapping](https://github.com/Zongsoft/discussions/blob/main/src/Zongsoft.Discussions.mapping) 和[第 51 稿命令文件](../evaluation/database/Reporting.Messages.mapping) | XML 小驼峰元素与属性，container 提供命名空间，command 内顺序声明 parameter | 无数据表实体、驱动 SQL 脚本、输出参数或数据库可变性。用 request 与 response 完整描述物理契约 |
| [MetadataFileLoader](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Data/src/Metadata/Profiles/MetadataFileLoader.cs) | 发现资源与解析文件分工 | 宿主显式给出来源修订下的文件或受信包清单。禁止从报表所在目录自动加载映射 |
| [MetadataFile](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Data/src/Metadata/Profiles/MetadataFile.cs) 和 [MetadataFileResolver](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Data/src/Metadata/Profiles/MetadataFileResolver.cs) | Load 入口、XmlReader 逐层解析、固定词汇、按元素定位问题 | 严格核对根名称和命名空间，拒绝未知成员与任意脚本。解析流由调用方拥有 |
| [DataCommandBase](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Data/Metadata/DataCommandBase.cs) 与 [DataUtility.Qualify](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Data/DataUtility.cs) | Namespace、Name、QualifiedName 以及点号拼接规则 | 先校验标识符再调用 Qualify。命令必须能直接构造现有 QueryRequest.Command |
| [DataCommandCollection](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Data/Metadata/DataCommandCollection.cs) 和 [参数集合](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Data/Metadata/DataCommandParameterCollection.cs) | 通过名称查找，参数声明有稳定顺序 | 框架这两处使用 OrdinalIgnoreCase。Reporting 的命令、参数和字段按 Ordinal，HTTP 头另按不区分大小写处理 |
| [Mapping.Loader](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Data/Mapping.cs) | 分离来源加载与命令注册，发现冲突时给出来源标识 | 不把工作区级批准项写入进程全局的数据命令集合。先完整构造新修订，成功后一次发布 |
| [QueryDescriptor](../../core/src/Data/QueryDescriptor.cs) 与 [QueryBinder](../../core/src/Data/Drivers/QueryBinder.cs) | 复用类型检查、CanOmit、Nullable、顺序和实参绑定 | 驱动只做第二段绑定，从已验证的 Argument 写入具体的 HTTP 请求成员 |

### 2.2　文件名为什么选择 .httpx

> [第 59 稿](59-HTTP查询归属与报表发布设计评审稿.md)评估定义归属和发布方式后，评审样例改用 `.httpx`。XML 命名空间、命令限定名和报表文件格式不变。

当前 MetadataFileLoader 递归查找 `*.mapping`。MetadataFileResolver 接受 schema 或 mapping 根节点，主要按 LocalName 分派，解析 command 时会处理数据库参数和脚本。仅更换命名空间不能确保 HTTP 文件脱离该流程。

| 方案 | 判断 |
|---|---|
| 直接使用 `.mapping`，以 driver 区分 | 数据库加载器已经取得文件，需要改变现有加载或扩展机制。HTTP 请求、响应与权限生命周期也会耦合到数据命令 |
| `.http.mapping` | 同样命中 `*.mapping`，不采用 |
| `.mapping.http` 或 `.http.xml` | 能够隔离，但扩展名不能直接区分专有映射和其它同类文件 |
| **`.httpx`** | 独立发现，可以关联编辑器和 XSD。文件内容保留框架熟悉的层次。推荐 |
| 在 `.rptj`、`.rptx` 中内嵌完整 URL、头和 JSON 模板 | 报表发布范围与后端访问配置混在一起，复用与批准边界都难以保证 |

建议根元素只接受 `schema`，默认命名空间为 `http://schemas.zongsoft.com/reporting/http`，不带版本号。比较展开后的名称，前缀不影响语义。部署修订由批准目录管理，XML 文件不携带用于选取历史入口的修订号。语法演进遵循当前设计阶段的直接更新原则，未知词汇应明确拒绝。

### 2.3　一个命令、一份映射、一份结果

- 一个文件允许多个 container。容器名可以有多段，每段符合 Reporting 的名称规则。命令名为单段，容器名与命令名以点号组合，完整引用还要满足 160 字符的现有限制。
- 同一来源修订允许多份文件贡献命令，也允许分开声明相同的容器。按完整限定名检查唯一性。重复命令同时指出首处和冲突处，禁止依靠文件顺序覆盖。命令名只差大小写但宿主目录或后端会合并时，在批准前拒绝歧义。
- 每条命令只交付一个选定数组，`ResultIndex` 必须为 0。若一个业务响应有两种不同结果，先发布不同名称与完整契约。首版不允许通过 ResultIndex 跳到不同数组，也不把 Script、TableOrView 解释成 URL。
- 报表查询和 Shared 最终都能指向该命令。同名入口可以存在于不同来源、工作区或修订。只用限定名缓存或授权会造成串用。

## 3　Mapping 对象模型与加载方式

### 3.1　Mapping 的粒度

建议沿用第 57 稿的 `HttpQueryDriver.Mapping`，代表一条已经解析并通过静态检查的命令。一个 XML 文件产生一份有序命令集合。文件与容器只是组织和定位单位，运行时不需要遍历两层树来找命令。

```text
HttpQueryDriver
├─ Mapping                                      public sealed，单条命令
│  ├─ Namespace / Name / QualifiedName          public，只读
│  ├─ Descriptor                               public，复用 QueryDescriptor
│  ├─ Load(Stream, ...)                        public static，返回 Collection
│  ├─ Collection                               public sealed，有序且可按限定名查找
│  ├─ Request                                  internal，固定请求与写入位置
│  │  ├─ Query                                 固定值或形参序号
│  │  └─ Header                                已核准的固定请求头
│  ├─ Response                                 internal，记录定位及行约束
│  │  ├─ Column                                字段序号、属性路径、线上类型
│  │  ├─ Check                                 受信上下文核验
│  │  └─ Key                                   输出序号与比较方式
│  ├─ Pagination / Consistency / Limits         internal，协议与来源附加限制
│  ├─ Path                                     private，已解码的有界属性段
│  └─ Reader                                   private，解析与位置索引
└─ Pages                                       private，单次请求和读取状态
```

代码实现时，同名嵌套类型与属性应避免冲突。上图表示概念归属。内部字段可直接命名为 `_request`、`_response`，需要访问器时选用不同名称或通过创建方法传给 Pages。不必为 XML 中每个节点建立一个公开 C# 类型。

```csharp
// HttpQueryDriver 内的签名草案，省略方法体及接口实现。
public sealed class Mapping
{
	public string Namespace { get; }
	public string Name { get; }
	public string QualifiedName { get; }
	public QueryDescriptor Descriptor { get; }

	public static Collection Load(Stream input, string? identifier = null);

	public sealed class Collection : IReadOnlyList<Mapping>
	{
		public int Count { get; }
		public Mapping this[int index] { get; }
		public Mapping this[string qualifiedName] { get; }
		public bool TryGetValue(string qualifiedName, out Mapping? mapping);
	}
}
```

- `Load` 不关闭调用方提供的流。identifier 是用于错误定位的安全来源标识，不能作为打开相邻资源的路径。宿主文件、嵌入资源和批准目录提供的只读流都使用此入口。首版无需另一套公开 Resolver、Loader、IHttpMapping 或 Builder。
- Collection 保留文件内声明顺序，用不可变数组和 Ordinal 索引支持枚举与名称查找。可借鉴 [ReportDefinition.NamedCollection](../../core/src/Definitions/ReportDefinition.NamedCollection.cs)。它的构造为程序集内部成员，驱动项目不能直接构造，不为此放宽公共库可见性。
- 形参直接复用 `QueryDescriptor.Parameter`。结果列复用 `ResultField` 与 `ResultSchema`。物理映射只保存必要的路径、线上约束和预绑定序号，不重复建立另一套可改写的类型、别名和默认值对象。
- 对外只给可信宿主装配所需的名称和 Descriptor。设计器经批准的目录读取逻辑描述，无权下载原文件。Mapping 不保存访问令牌、站点值、实参数组、页游标、重试次数、已取得的 R7 或响应对象。诊断与 ToString 不展开请求。
- 首版 Mapping 采用密封只读类。只用来保存少数序号及标志的小值可以用只读结构体。解析过程的临时表在 Load 内部结束，不引入公共可编辑模型。

### 3.2　四个阶段分别验证什么

| 阶段 | 输入 | 必须完成 | 成功产物 |
|---|---|---|---|
| 读取文件 | 受控字节流、来源标识 | 根元素、命名空间、层级、必填和互斥项、类型、长度、名称及声明顺序 | 私有候选节点及源码位置 |
| 构造命令 | 候选节点 | 绑定形参、拒绝重复写入、编译记录与列路径、绑定排序键、验证分页和版本组合 | 冻结的 Mapping 与 Descriptor |
| 可信发布 | Mapping、来源修订、允许访问的接口和协议 | 核对真实目标、固定值、身份与授权能力、实际排序、版本保证、请求上限、必要上下文和兼容性 | 固定批准记录与 RequestId |
| 运行 | QueryContext、最新 Limits、已批准依赖 | 检查命令、实参与批准项一致，绑定实际身份、有效期限和预算，逐页执行 | 单次 Pages 与 DatasetReader |

只有最后一个阶段读取业务数据。Load 成功只证明文件可解释。发布服务可以另行执行受控契约探测和集成测试，正式的 Validate 不在整份报表预检阶段访问第一页。

### 3.3　XML 结构的取舍

```text
schema
└─ container+                name
   └─ command+               name
      ├─ parameter*          name / type / nullable / canOmit / length / precision / scale
      ├─ request             method / path
      │  ├─ query*           name + (value 或 parameter)
      │  └─ header*          name + value
      ├─ response            records
      │  ├─ check*           path / wireType / context
      │  ├─ column+          name / label / path / type / nullable / role / wireType / precision / scale
      │  └─ key
      │     └─ member+       name
      ├─ pagination          type / size
      ├─ consistency         mode / requestHeader / responseHeader
      └─ limits?             maxPages / maxRequests
```

采用固定子元素顺序，属性顺序无关。形参、查询项、头与列直接重复，省略没有独立配置的集合容器。key 具有复合顺序语义，保留独立节点。pagination 同时读响应和写请求，consistency 跨所有页面，故两者与 request、response 并列。limits 只能收紧宿主限制。

## 4　请求定义与两段参数绑定

### 4.1　公开参数与物理参数分开

| 写法 | 优点 | 局限 |
|---|---|---|
| `<parameter name="region" alias="area" />` | 简单的一对一改名很短 | 难表达同名但位置不同的目标、固定值、系统保留项和缺省规则 |
| 在 URL 或 JSON 中嵌入花括号模板 | 接近手写请求 | 编码层次、null、路径与查询项边界和静态检查复杂 |
| **先声明 parameter，再由 request 引用** | 逻辑描述独立、物理位置明确、可在装配期消除名称查找 | XML 略长。采用此方式 |

```text
ReportParameter businessDay
  → QueryArgument(parameterName = businessDay, name = date)
  → QueryDescriptor.Parameter date
  → QueryBinder.Argument(date, DateOnly)
  → request/query(name = day, parameter = date)
  → day=2026-12-16
```

第一段沿用 Reporting 的参数约束。第二段只负责把已核验的值写入批准的物理位置，不回头读取参数字典，不从运行上下文任意查属性。

**不能假设 Argument 的数组下标就是形参序号。** 示例的形参是 `[date, channel, region]`，实参是 `[date, region]`。现有 [QueryBinder.Bind](../../core/src/Data/Drivers/QueryBinder.cs) 按声明顺序生成实参，未建立映射的可省略项没有条目。

建议 OpenAsync 一次按目标序号与实参顺序合并，维护独立的存在标记。若目标与本次 Argument.Parameter 相同，记录其值并推进实参。未相同且 CanOmit 为真则留下空位，否则失败。收尾检查没有多余项。相同 Descriptor 下可以按对象身份快速匹配。若 Shared 的公开描述经重命名、裁剪或收紧，发布时先绑定显式的公开序号到物理序号映射，运行时按这张表取值，不跨两个描述对象强求引用相同。

第二段执行时，query 上的 parameter 已解析为固定序号。每页复用已验证的稳定业务值和固定选列。只有 page 与协议版本等系统成员随位置变化。参数准备开销与形参和实参个数成线性关系，不随记录行数增加。

### 4.2　缺席、空值和默认值

| 声明与输入 | 处理 |
|---|---|
| `canOmit` 未写或为 false，报表未映射 | QueryBinder.Validate 报缺少必要映射 |
| `canOmit="true"`，报表未映射 | 物理请求完全省略对应项，不能输出空字符串 |
| 报表有映射，参数没有用户值但有默认值 | 先由 ParameterValues 绑定，按得到的值传递。HTTP 层不再应用第二份默认值 |
| 报表有映射，允许空值，命令形参不允许空值 | 定义对接时即拒绝。不能只因为某次输入恰好非空就放行 |
| 已绑定的空字符串 | 目标为字符串且允许该值时输出 `name=`，与省略区分 |
| JSON 的显式 null | 只能在物理协议明确支持时传递。首版 GET 没有无歧义的 null 编码，语义检查拒绝 nullable 为真的查询串形参 |

parameter 声明沿用 Nullable 和 CanOmit，均默认 false。二者分别回答“显式 null 是否合法”和“是否必须建立映射”。不引入 Required、direction 或默认 value。需要固定值时使用 `query.value`，不会产生命令形参。XSD 允许描述 Nullable，目标位置是否合法由第二层检查。响应列仍然可以声明可空。

### 4.3　物理位置和编码

- **method、path。** 评审子集只接收 GET 与相对于已批准服务根的静态路径。每段只接受 ASCII 字母、数字、下划线、连字符、点和波浪号。拒绝空段、单独的点与双点、绝对地址、前导斜杠、百分号、查询串和片段。禁止模板改写目标。服务根须按目录语义保留已有路径前缀。对照 [RFC 3986 的路径解析规则](https://www.rfc-editor.org/rfc/rfc3986#section-5.2)。
- **query。** 每项必须在 value 与 parameter 中明确选一。name 为物理名称。固定字符串包括空串，不能当变量再解释。首版一个公开形参只允许被消费一次，拒绝未使用形参与同名重复写入。为减少网关歧义，物理查询项按 OrdinalIgnoreCase 查重。协议先保留 page。
- **header。** 只允许批准的固定业务头，样例为 X-Data-Schema 与 X-Json-Behaviors。即使头名获准，选列和序列化选项仍须核对。拒绝控制字符。Host、Authorization、Cookie、内容长度、压缩、连接控制和路由转发头归宿主或客户端，不能由映射声明。版本请求头只能由一致性策略生成。
- **值。** 对整型用不变文化十进制，布尔用小写 true 或 false，日期用 yyyy-MM-dd。金额先满足声明精度和标度，再用不变文化固定小数写出。Instant 在批准的协议中固定采用保留偏移的 ISO 时间格式。字符串不自动 Trim。以 UTF-8 对每个查询名称和值分别编码一次，再添加分隔符。先核算编码后的最大字节与完整请求长度，禁止对整条 URL 重复编码。
- **首版排除。** 暂无自由正文、动态路径、任意 HTTP 头、列表参数、脚本或反射表达式。需要 POST 查询时，建议新增结构化的 JSON 正文节点，明确字段的常量、参数、缺省和 null 语义，使用 JSON 写入器生成。只有已批准的读取契约才可启用重放。当前 XSD 和加载入口必须拒绝这类未实现配置。

## 5　JSON 记录路径和列映射

### 5.1　只需要定位对象成员和一处记录数组

建议采用 [RFC 6901 JSON Pointer](https://www.rfc-editor.org/rfc/rfc6901#section-4) 的**对象成员子集**。`response.records` 从响应根定位唯一数组，`column.path` 和 `check.path` 从一条记录的对象根定位标量。它们不接受表达式、父级回溯、递归搜索、过滤、数组下标访问或联接多个数组。

| 表达 | 含义 |
|---|---|
| `records=""` | 根值必须是数组。空串明确表示根，缺少 records 属性报错 |
| `records="/result/items"` | 依次进入 result、items，末端必须为数组 |
| `path="/store/id"` | 当前行的 store 对象内的 id |
| `path="/store.id"` | 当前行里名字恰为 store.id 的属性，点号无分隔含义 |
| `path="/a~1b/~0key"` | 依次匹配名为 a/b 与 ~key 的属性 |
| `path="/~01"` | 匹配名为 ~1 的属性。按规定先处理 ~1，再处理 ~0 |
| `$.rows[*]`、`/a//b`、`/a~2b`、`/a/*` | 样本语法拒绝，分别缺乏前导斜杠、包含空段、非法转义和保留的通配段 |

路径按 XML 属性解码后的字符串处理，不进行 URI 解码。记录路径以外的空串、空成员名和独立的星号段在首版禁用。数字段只能匹配对象中同名的属性，遇到数组时不会转成位置索引。匹配按 Ordinal，大小写不同的 JSON 属性不互相替代。JSON 中等价的转义属性名解码后仍然视作重复。

与点分路径相比，这种写法能直接表达带点号的业务属性。与通用 JSONPath 相比，驱动可以预先知道需要匹配的位置、是否要进入对象以及何时能交出一行。对于固定层次的报表接口，额外的搜索和条件选择会增加行数语义和工作空间的不确定性。

### 5.2　映射装配时消除逐行路径查找

建议将记录路径和行内路径分别编译。第一个只负责在响应中定位唯一数组。第二个合并 column 和 check 的共同前缀，叶节点指向输出序号或内部检查操作。每段提前解码并持有已验证的 UTF-8 名称。

```text
响应根
└─ result
   └─ items                    唯一数组
      └─ 每一项的对象根
         ├─ store
         │  └─ id              column[0] → storeId
         └─ amount             column[1] → target
```

1. 读取映射时拒绝重复叶节点、同时声明 `/store` 为标量与 `/store/id` 为嵌套列、无效数组位置或同一路径重复输出。多个不同叶子可共享同一对象前缀。显式限制总列数、路径段数、单段长度、深度和节点数。
2. 解码时保留有限深度的当前位置与当前行已见位图。小节点直接对预编码名称作 ValueTextEquals，分支较多时实测后再决定是否建立查找表。不得每行拆路径或遍历整份映射。
3. 每项必须为对象。进入行时清零已见标志。按匹配的输出序号写入行槽。检查列独立保存，不占输出序号。记录结束时检查所有声明成员、校验值与排序键，再交给 RowReader。重复字段即使值相同也失败。
4. 根数组或包装对象中的记录数组只能出现一次。缺失、重复、null、对象代替数组、数组元素为 null 都是协议错误。空数组还须满足分页规则。最后一项之后继续解析直至完整文档结束。
5. 本稿首版严格检查记录及包装结构，拒绝未声明的额外业务字段或响应节点。若将来必须接纳其他元数据，增加有限的已知元数据路径和跳过规则，仍然执行字节与深度上限。不能忽略可能代表失败的业务状态。

[MappingChecks.cs](../evaluation/http/MappingChecks.cs) 使用小型 JsonDocument 验证路径解释和列顺序，便于独立对照。正式驱动沿用第 57 稿的增量 Utf8JsonReader，不在每页或每行生成 DOM。旧的 [HttpQueryChecks.cs](../evaluation/HttpQueryChecks.cs) 验证流式行为，两个实验的职责不同。

### 5.3　逻辑列与线上类型

| XML 成员 | 用途 | 首版约束 |
|---|---|---|
| name、label、role | 输出字段名、默认标签与设计用途 | 均必填。name 唯一，role 用 dimension、measure、detail |
| type | 输出的 FieldType | string、int64、decimal、boolean、date、instant |
| wireType | 仅在来源更窄时补充线上取值范围 | 省略表示对应逻辑类型的标准 JSON 表示。uint16、uint32 仅用于安全扩大到 int64 |
| path | 当前行内的成员位置 | 必填，非空，定位一个标量 |
| nullable | 是否允许明确的 JSON null | 默认为 false。true 也要求成员真实出现。缺少父对象不会自动生成一组 null |
| precision、scale | 十进制约束 | decimal 同时声明精度和标度，按现有 ResultSchema 规则核对。其余类型禁止 |
| key/member | 核对交付顺序的字段列表 | 每个 name 引用一个输出列。首版采用非空 int64 升序键，允许复合键，不重复 |

字段顺序、名称、类型、可空性、精度与标度进入技术结构核对。当前 [QueryBinder.Matches](../../core/src/Data/Drivers/QueryBinder.cs) 没有比较 Label 和 Role。映射的默认标签是“目标金额”，示例报表覆盖为“销售目标”，可以通过实际校验。交付批次使用报表最终 Schema。不要将展示标签当作线上字段名。

请求 sort 告诉服务端如何排序，key 告诉驱动如何验证顺序。两者的名称可能根本不同，不能从结果列名生成未知服务端的排序串。批准时要核对请求排序、实际唯一性和比较方向。只有严格升序检查无法保证跨页版本一致。

## 6　用 Discussions 校验内部字段与完整性

以下是第 57 稿论坛请求的完整映射。

```xml
<?xml version="1.0" encoding="utf-8" ?>
<!-- Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License. -->
<schema xmlns="http://schemas.zongsoft.com/reporting/http">
	<container name="Discussions.Forums">
		<command name="List">
			<request method="GET" path="Discussions/Forums">
				<query name="sort" value="ForumId" />
				<header name="X-Data-Schema" value="SiteId,ForumId,GroupId,Name" />
				<header name="X-Json-Behaviors" value="casing:camel" />
			</request>
			<response records="">
				<check path="/siteId" wireType="uint32" context="siteId" />
				<column name="forumId" label="论坛编号" path="/forumId" type="int64" wireType="uint16" role="dimension" />
				<column name="groupId" label="分组编号" path="/groupId" type="int64" wireType="uint16" role="dimension" />
				<column name="name" label="论坛名称" path="/name" type="string" role="detail" />
				<key>
					<member name="forumId" />
				</key>
			</response>
			<pagination type="zongsoft" size="2" />
			<consistency mode="live" />
			<limits maxPages="20" maxRequests="20" />
		</command>
	</container>
</schema>
```

这条命令没有任何业务形参。`SiteId` 出现在 X-Data-Schema 中，返回的 `siteId` 由 check 与本次已验证的站点标识比较。`context="siteId"` 是适配器声明且宿主批准的一个有类型的检查值名。它的取值范围固定，禁止反射、搜索服务、取环境变量或从报表参数回填。宿主只为已绑定的入口提供允许的检查值。

| 成员 | 来源 | 此例用途 |
|---|---|---|
| 读者凭据 | 宿主的受控 HTTP 客户端与身份服务 | 服务端按真实读者鉴权、过滤、计算总数并分页 |
| 受信站点 | 当前执行作用域 | 进入查询前确认站点与身份可用，运行时核对每行 |
| siteId | 响应内部检查列 | UInt32 严格核对，未出现、为 null 或不一致均使读取失败 |
| forumId、groupId | 响应的 UInt16 | 各自检查范围，再直接扩大为 Int64 |
| name | 响应字符串 | 限长后成为第 3 个输出字段 |

**check 只能检测违约。** 服务端必须先按站点和身份过滤，计数也必须来自同一授权结果。不能下载其它站点的数据后执行本地过滤，更不能仅凭校验若干返回行证明零行场景已经正确授权。发布策略若要求 SiteId 检查，缺少 check、遗漏选列或当前上下文无法提供该值都应在开始请求前失败。

空数组只会触发协议与总量核对，不会出现一次虚构的行校验。此命令仅覆盖已批准的无筛选论坛明细。不能把它自动替换到第 54 稿带 groupId 的 Shared 修订，也不能把当前单站点的 forumId 唯一性推到跨站点查询。

## 7　分页规则、版本策略和资源上限

### 7.1　按协议选择，避免自由拼装

首版 `pagination`、`consistency` 都必须出现。允许少量明确的协议组合，禁止凭某个可选属性是否出现猜测读取语义。

| 声明 | 读取规则 | 拒绝条件 |
|---|---|---|
| `pagination type="zongsoft" size="50"` | 用固定正数 S 生成 page 请求项，从第 1 页开始。读取单个 X-Pagination，独立保存 Index、Count、Total | 手写 page、页号或页数错误、大小超限、缺头、条数或总数变化 |
| `consistency mode="live"` | 明确允许跨页实时观察。检查页号、条数、排序及终点，不发布未经证实的固定版本 | 带有固定版本头配置，或宿主要求固定读取 |
| `consistency mode="fixed"` | 必填 requestHeader 和 responseHeader。首个有效响应固定可信版本，后续请求携带，响应逐页匹配 | 缺头、错误范围、版本变化、过期、客户端不支持，或与手写头及保留头冲突 |
| `limits maxPages="40" maxRequests="42"` | 收紧最大逻辑页数和实际发送次数。省略 limits 则沿用受信默认值 | 非正数、超过数值表示范围、与强制政策冲突或实际余量不足 |

Zongsoft 页号协议已经包含请求项名称 page、页号和大小编码、响应头 X-Pagination、总数规则与严格终点条件。首版只对外开放 size，避免同一协议还要配置八个会互相冲突的名称和格式。第 57 稿的特殊空集例外未在本版 XSD 中开放。空集默认要求首屏 `1/0(0)` 与完整空数组。

`live` 与 `fixed` 均不能由报表临时切换。若接口需要固定结果，批准服务要验证它保证同一查询、读者、筛选、顺序及数据版本。样例固定协议采用可公开的 `X-Result-Version`。物理头名是传递规则，R7 是运行期的某个返回值，HTTP 映射修订独立于二者。不同来源还需分别配置允许读取与回送的头名。不能把任意返回头内容自动转发给服务。

### 7.2　两页固定读取示例

设门店目标接口 S 为 50，返回 51 行。

| 步骤 | 读取位置 | 处理 |
|---|---|---|
| 首次请求 | page=1%7C50 | 发送已绑定业务值。没有预先指定 R7，不能接受作者传入的版本 |
| 第一页响应 | X-Pagination 为 1/2(51)，版本 R7 | 固定 R7，读满 50 行，记录最后键，完整核对尾部并释放 |
| 第二页请求 | page=2%7C50，附加 R7 | 其它请求成员保持不变。是否允许重试取决于批准的可重放能力 |
| 第二页响应 | 2/2(51)，版本 R7 | 恰好 1 行且键更大。最后一页和正文验证完成后保存 EndInfo(51, R7, null) |
| 第二页冲突 | 返回 R8 或 2/2(52) | 整次失败并撤销候选结果，无成功 Completion |

`maxRequests - maxPages` 不代表重试次数。重试策略由受信来源确定。取到一页中的第一行业务数据并交给 RowReader 后，禁止整页重放。响应头、被拒的响应、重试等待与正文传输各按第 57 稿计入对应限额。

### 7.3　哪些状态归映射，哪些归执行

| 归属 | 内容 |
|---|---|
| HTTP 映射修订 | 需要的协议、页大小、静态列和路径、版本要求、更严格的页数和请求数上限 |
| 受信来源及宿主 | 地址、允许的请求和头、身份来源、并发、硬限制、重试条件、连接与网络策略 |
| 单次 Pages | 实际页面、当前版本、上一排序键、读取进度、剩余时间、已发送请求数和取值委托 |
| DatasetReader 与执行器 | 本次有效 Limits、批次计量、工作预留与保留账目、清理和完成裁决 |

Mapping 可以预先计算路径深度、列数、每行位图、转换方式和最大已知物理值。无法在文件中承诺本次还有多少工作内存。打开时用宿主配置、本次剩余额度和已知解码成本共同确定 H，按照第 57 稿一次预留 S，向行工厂传递 `limits.WithMaxWorkingBytes(S - H)`。缓存中的静态映射要按宿主的目录容量管理，不能将每次打开的可变状态放入共享缓存。

### 7.4　游标协议如何增加

建议下一种协议在获得真实接口后作为明确的分页分支增加。需要成组规定首次是否带游标、下次请求的物理位置、从响应根取得 next 与 last 的路径、空页规则、缺失与 null 的区别、游标长度和历史上限。元数据路径的起点是响应根，列路径的起点是一条记录。编译时禁止把控制成员放进重复的记录数组。

仅凭 `next` 存在不能推断固定版本，游标的重放资格也独立于版本策略。若版本只能在页尾获得且本次读取允许迟到验证，交出的行保持候选状态。若准入规则要求交行前确认版本，必须在头或记录之前得到验证。首版未声明游标、偏移、短页推断和任意 next URL 的语法。

## 8　加载、发布和错误定位

### 8.1　静态解析与严格校验

1. 通过宿主的受信文件清单取得流。限制文件数、字节数、命令数、XML 深度、属性长度、形参、列和路径规模。禁止 DTD、外部解析、脚本、相邻文件和远程 XSD。XML 解析器不持有外部资源加载权限。
2. 校验 `{http://schemas.zongsoft.com/reporting/http}schema`，再逐层核对元素的命名空间与局部名。业务属性不带命名空间。未知属性、未知枚举、错位节点、重复单例、缺少必填成员和混合正文均拒绝。枚举按文档词汇精确匹配。固定字符串的空白不能因通用 Trim 意外改变。
3. [httpx.xsd](../evaluation/http/httpx.xsd) 约束结构与基本词法，便于编辑器和离线验证。运行库可用固定的 XmlReader 解析器实施同样的规则，避免每次打开都验证 XSD。需要建立结构样本的一致性测试，防止两份定义漂移。
4. 跨节点关系、路径重叠、目标类型、保留项冲突与批准能力必须单独核对。XSD 校验通过也不能证明这些关系正确。实例中的 XML 命名空间若被改成 Data 命名空间，实验一度仅靠文档校验未能及时识别，现已先检查根展开名。

### 8.2　修订与发布

建议以“工作区、稳定来源标识、来源修订、命令限定名、驱动契约修订”定位候选映射。RequestId 绑定实际批准的命令、所选输出、映射内容、身份与访问策略引用、Shared 入口的额外限制。哈希只能辅助识别内容，不能替代访问许可。优先使用不可变的部署修订与明确的审批标识，不依赖文件时间戳或 ToString。

同一批文件全部解析、检查并取得批准后一次替换目录。失败时继续服务原有获准修订，不能悄悄将新请求绑定回旧命令。已固定的执行计划不因同名文件覆盖而换查询。已撤销的批准项在执行时仍须拒绝，不能靠缓存绕过。新运行按新批准记录重新解析。文件语法更新不要求提供降级或多套解析器。

| 变化 | 需要做什么 |
|---|---|
| 只改报表标签或布局 | 不改 HTTP 映射，继续检查最终技术结构 |
| 命令默认说明、映射标签变化 | 更新目录描述。若批准记录基于完整文件修订，按新修订发布，不就地改写 |
| 物理 URL 路径、排序、列路径、页大小、check、版本模式或限额变化 | 即使输出结构完全相同，也须重新核验部署内容和批准记录 |
| 公开形参、输出字段、精度、可空性或顺序变化 | 重新检查 QueryDescriptor、绑定与使用该契约的 Shared 修订 |
| 一次运行读到 R7，下一次读到 R8 | 不改变 Mapping。每次从首个有效响应独立固定本次版本 |

### 8.3　诊断的两个位置

建议沿用 ReportDiagnostic 的阶段、资源化消息和关联位置。映射加载错误记录受信资源标识、限定命令、XML 行列和成员路径。报表引用错误记录本地数据集、参数或字段路径。能建立关联时保留双方位置，面向普通读者只给必要的安全信息。

| 错误 | 主位置 | 关联位置 |
|---|---|---|
| 重复命令 | 后一次 command 的 name | 首次声明的文件与行列 |
| query 引用了未声明的 Region | request/query 的 parameter | 当前命令的形参集合。大小写相近仅作提示，不自动修正 |
| 查询项试图写 page | request/query 的 name | pagination 的 type |
| 两列路径一项是另一项前缀 | 后出现的 column.path | 已占用该节点的 column 或 check |
| 报表缺少必需形参 | 本地数据集绑定路径 | Mapping 的 parameter 位置 |
| 页内金额不是声明的十进制 | 数据集、页号、页内行与 target | 映射字段路径和受控的字节位置 |

不要把鉴权头、请求实参、保密游标或原始业务正文写入错误消息。文件加载时可收集互相独立的多个命令错误。畸形 XML、额度超限或失去可靠的子树边界时停止，不能发布半份目录。

## 9　实验结果与适用范围

在仓库根目录运行以下命令。

```powershell
dotnet run --file docs/evaluation/http/MappingChecks.cs -c Release -p:GeneratePackageOnBuild=false -p:NuGetAudit=false
```

该文件程序通过项目引用使用真实的 Reporting 公共库，不注册数据库映射，不访问业务站点。样本代码为验证设计而保留，XDocument 和 JsonDocument 仅用于小型夹具。

| 实验 | 结果 |
|---|---|
| XML 和 XSD | 两份映射均通过结构校验。文件匹配检查确认 `*.mapping` 不拾取这两个 `.httpx` 文件 |
| 多命令组织 | 使用 Zongsoft.Data.DataUtility.Qualify 生成限定名。一个容器两个不同命令可解析，重复限定名被拒绝 |
| 报表绑定 | ReportDefinitionReader 读入 targets.rptj，ParameterValues 与 QueryBinder 完成绑定，标签差异不影响技术结构 |
| 形参位置 | 省略中间的 channel，实参为 date、region。第 2 个实参仍指向第 3 个形参对象，area 正确编码 |
| 查询结构反例 | 把 channel 改为不可省略或颠倒输出列顺序，现有 QueryBinder.Validate 都能拒绝 |
| 路径 | 正确读取嵌套门店与金额，验证根数组空路径及 ~1、~0、~01 的解释 |
| 映射反例 | 25 个变体均拒绝，含错误根命名空间、DTD、绝对路径、异常路径段、参数未声明或重复、保留项、无效版本组合、路径重叠、无效窄整数映射和重复命令 |

这里验证了“文件 → 描述 → 真实报表绑定 → 请求片段和小型响应投影”。第 57 稿另行验证了回环 HTTP 传输及增量解码。两项实验尚未组成一条正式的端到端驱动。生产实现还需验证跨文件原子发布、共享入口裁剪、版本及身份保证、流式路径编译、取消、内存预留、结果封存和失败回滚。XSD 也不应作为已发布的稳定格式对外承诺。

## 10　设计决定

1. 文件使用 `.httpx` 与无版本号 XML 命名空间，保留 schema、container、command、parameter 的框架组织方式，宿主按受信清单装配。
2. 一条命令生成一个只读 Mapping 与一份 QueryDescriptor。报表继续引用 Command 或 Shared，首版结果序号只允许 0。
3. 参数逻辑声明与物理位置分开。固定业务值、公开输入、受信上下文与协议控制项各自有明确来源。首版 GET 只接受结构化查询项和批准的固定头。
4. 单一记录数组配合对象成员路径，column 决定输出顺序，check 验证内部字段，key 核对交付顺序。使用预先编译的属性路径与受控的逐行解码。
5. pagination、consistency 和 limits 独立声明，由发布端验证组合。首版限定第 57 稿的页号协议，优先验证具体接口，再增加游标、POST 或其它协议分支。
