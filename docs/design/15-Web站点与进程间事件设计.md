# Web 站点、前后端独立部署与事件通知

[维护索引](../README.md) · [任务与验收](../planning/06-单人开发计划与里程碑.md)

[框架装配](12-框架复用与插件依赖.md) · [模块架构](07-报表服务器架构与扩展契约.md) · [任务计划](../报表服务器-开发计划.html#tasks)

**部署结构**　`default` 是唯一的 Web API 站点，同时装配 `Zongsoft.Reporting.Storages.Web` 与 `Zongsoft.Reporting.Rendering.Web`，按需启用交互取数。React 应用独立构建、部署和升级。Web 与 execute 共用管理库驱动，render 只负责输出。Web、execute、render 可通过宿主配置接入已有 ZeroMQ 服务，独立交付时另行部署消息服务。

**设计范围**　下面的目录、端口、事件名和配置均为规划。站点表示装配角色，多个实例可使用同一角色。前端、Web、后台进程可以独立更新。

## 1　为什么一个 Web 站点足够

部署清单按 [Zongsoft.Hosting](https://github.com/Zongsoft/hosting) 的 host 和 site 叠加。web.deploy 装配各模块的 Web 插件及其实现依赖。default.deploy 引用系统存储与交互取数清单，底层驱动由 hosting/packages 统一选择。

设计、查看、发布、订阅是同一份报表上的动作。内部人员和外部客户按工作区、资源、操作及数据范围授权。即使只开放查看器页面，服务端仍需逐次校验权限。只有出现独立身份体系、独立发布周期或明确要求对外网络完全不暴露管理路由时，再评估单独的外部站点。

### 单站点的物理结构

```text
web/                         React 工程，单独发布 dist
hosting/
├─ web/default/              唯一 Web API 宿主
├─ daemon/                   共用后台宿主，每个部署实例有独立工作目录
├─ packages                  框架插件、驱动和消息客户端
└─ .deploy/
   ├─ .shared/
   │  ├─ storages.deploy     Web 与 execute 共用的系统存储
   │  └─ sources.deploy      业务源插件与驱动
   └─ default/               部署方案名
      ├─ web.deploy          各实现模块的 Web 插件，按 host 装配
      ├─ default.deploy      唯一 Web 站点，按 site 装配
      ├─ daemon.deploy       后台公共清单
      ├─ execute.deploy      长任务、查询、定时订阅
      ├─ render.deploy       渲染与输出
      └─ script.deploy       按需独立启用
```

`web.deploy` 由 `host=web` 选择，`default.deploy` 由 `site=default` 选择，两者在同一进程中叠加。多个 Web 副本使用相同站点定义即可。暂不增加 worker 站点，避免给渲染进程引入业务数据库权限。

## 2　Web 和 execute 共同需要哪些插件

例如管理库选 PostgreSQL，订单来源是 MySQL，目标数据来自 Web API。

| 动作 | 所需能力 | 执行位置 |
|---|---|---|
| 打开设计器，显示已保存的数据集、列、参数和当前草稿 | Zongsoft.Reporting.Storages、Zongsoft.Data、Zongsoft.Data.PostgreSql | Web 读管理库，无需访问订单库 |
| 订阅触发，读取计划、当前发布稿及有效权限 | 同一管理库访问器和业务授权适配器 | execute 按相同的管理库和映射版本重读 |
| 试连、发现最新列、预览订单样本 | Zongsoft.Reporting.Data.MySql、Zongsoft.Data.MySql | Web 负责受限预览，耗时查询交给 execute |
| 预览目标接口返回的数据 | Zongsoft.Reporting.Data.Http | 与业务源查询使用同一授权和预算规则 |
| 查看已有快照、重新生成 PDF | 获准的报表定义、资源和快照读取入口 | Web 受理，render 生成输出，业务来源可离线 |

**同一数据库产品也要区分用途。** 管理库与业务库都用 MySQL 时，每个进程只需装配一份相应框架驱动。使用不同的访问器名称、连接和凭据，管理库连接不进入可选业务数据源列表。只关闭本地业务查询时，仍保留 Web 所需的管理库驱动。

| 插件 | Web default | execute | render |
|---|---|---|---|
| Zongsoft.Reporting | 是 | 是 | 是 |
| Zongsoft.Reporting.Storages、选定的身份与范围适配器 | 是 | 是 | 否 |
| Zongsoft.Data、所选管理库驱动 | 是 | 是 | 否 |
| 所选业务源插件及底层驱动 | 默认装配，可移除业务源部分 | 是 | 否 |
| Zongsoft.Reporting.Storages.Web | 是 | 否 | 否 |
| Zongsoft.Reporting.Rendering.Web | 是 | 否 | 否 |
| Hangfire 计划客户端及共享作业存储适配器 | 是 | 是 | 否 |
| Hangfire Server、订阅处理器、选定的投递通道 | 否 | 是 | 否 |
| 渲染工作器与选定的输出插件 | 否 | 否 | 是 |
| Zongsoft.Reporting.Rendering 排版实现 | 随 Rendering.Web 装入 | 否 | 页面输出时装配 |
| Zongsoft.Messaging.ZeroMQ 客户端 | 按连接配置 | 按连接配置 | 按连接配置 |

default 与 execute 通过内部配置选用同一系统存储，单机默认 SQLite，按需切换到 MySQL 或 PostgreSQL。memory 仅供各自进程独立测试，不能共享数据。每种物理驱动按系统存储和业务来源的并集装配一次。Web 和 execute 要配置相同的管理库、作业存储与授权策略。default 装入排版实现时不启动渲染工作器。render 通过受限读取服务取得本次运行的版面输入与获准快照，不直接查询管理库或业务库。

## 3　前后端分别发布

| 用途 | 前端静态站点 | 后端 API |
|---|---|---|
| 本机开发示例 | `http://127.0.0.1:4187` | `http://127.0.0.1:5287` |
| 域名示例 | `https://bi.example.com` | `https://api.bi.example.com` |
| 内网端口示例 | `https://reports.lan:8443` | `https://reports.lan:9443` |

- **独立产物**　前端产物来自 `web/dist`，由 Nginx 或 IIS 承载。后端包只包含 .NET Web 宿主、配置和插件。前端更新不重启 API，API 更新不重发前端。品牌、域名与 API 地址通过部署配置提供，静态资源可离线交付。
- **请求路径**　Vite 和 Nginx 示例使用 `/api/` 作为前端代理前缀。浏览器请求 `http://127.0.0.1:4187/api/health`，由前端站点转发至 `http://127.0.0.1:5287/health`。代理去掉一层前缀并保留后续路径和查询参数。
- **直接跨域（可选）**　若浏览器必须直接访问独立 API 地址，使用运行时配置提供地址，API 仅允许受信任的前端来源。联调覆盖预检、登录、身份续期、导出和带凭据下载。静态站点只对前端页面做路由回退，API 错误不得返回首页。
- **交付边界**　前端通过 `npm --prefix web run build` 生成独立静态文件。部署脚本、Web 清单及打包脚本只处理后端。Web 入口保留 `/health`，不提供前端页面。

## 4　Web 与 Daemon 如何协作

```text
用户 → React → Web API → 受理报表运行请求 → 返回 RunId
                         ↓
                EventExchanger → ZeroMQ → execute 处理器
                                           ↓ 复核执行权限
                               取数、计算、提交快照和输出任务
                                           ↓ 发送输出通知
      状态查询 ← Web API ← 结果登记服务 ← render 生成产物
```

报表事件表示运行、输出等状态变化，最小载荷类型放在 Zongsoft.Reporting.dll。事件交换器通过 [IEventChannel](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Components/IEventChannel.cs) 在进程之间传递通知，Subscriptions.Channels 则面向订阅收件人投递报表。由各业务插件注册相应处理器。宿主负责装配消息通道，产品插件清单保持现有依赖原则。

| 层次 | 框架入口 | 在报表系统中的职责 |
|---|---|---|
| 事件定义与发布 | [EventRegistryBase](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Components/EventRegistryBase.cs) | 在 Zongsoft.Reporting.Module 声明事件。提交后按稳定事件名发布，先本地处理，再进入交换器 |
| 交换器 | [EventExchanger](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Components/EventExchanger.cs) | Core 提供实例，按过滤规则向通道分发，收到远端事件后执行本地处理器 |
| 消息通道 | [ZeroQueueEventChannel](https://github.com/Zongsoft/framework/blob/main/messaging/zero/src/ZeroQueueEventChannel.cs) | 通过 [ZeroMQ 主插件](https://github.com/Zongsoft/framework/blob/main/messaging/zero/src/Zongsoft.Messaging.ZeroMQ.plugin) 挂到 `/Workbench/Events/Exchanger/Channels`，使用队列传输事件 |
| 业务处理 | [IHandler](https://github.com/Zongsoft/framework/blob/main/Zongsoft.Core/src/Components/IHandler.cs) | 按角色处理运行、输出、状态更新和取消请求，执行前复核权限 |

### 建议的首批事件

| 事件名 | 发布方 → 处理方 | 处理动作 |
|---|---|---|
| `Reporting:Run.Requested` | Web 或订阅执行器 → execute | 根据工作区和 RunId 处理运行请求 |
| `Reporting:Run.CancelRequested` | Web → execute、render | 核对取消状态并通知当前持有者 |
| `Reporting:Output.Requested` | 管理端 → render | 根据 OutputId 和尝试号获取授权后的 RenderRequest 与资源引用 |
| `Reporting:Output.Completed` | 产物登记完成后 → Web、订阅执行器 | 更新可见状态，按需投递。下载前再次校验权限 |

通知只携带必要的标识和版本信息，禁止传递连接、SQL、用户令牌、明细行和委托。Web 提供运行状态查询，Hangfire 负责定时触发。一个计划可产生多次运行，一次运行可产出不同格式。重新导出复用授权快照。

### 事件可靠性（待定）

实现跨进程通知时，再评估事件可靠性由事件总线还是业务系统负责，届时确定具体方案和验收条件。

### 消息服务的交付方式

通过部署配置提供事件连接和分组，未配置时不装配该客户端。缺少跨进程通道时必须明确报告依赖缺失，不能默认为远端任务已收到通知。

优先接入现有**兼容 Zongsoft ZeroQueue 协议**的服务。普通 ZeroMQ 端点需要另核对发现、广播和协议版本。复用服务时，同一部署环境使用相同的独立 Group，实例标识各自不同。Group 只隔离主题，不能替代授权。配置出站事件允许列表，避免转发其他业务事件。

独立或离线交付时单独配置一个 ZeroQueueServer 服务，使用 [ZeroMQ daemon 清单](https://github.com/Zongsoft/framework/blob/main/messaging/zero/src/Zongsoft.Messaging.ZeroMQ-daemon.plugin)。Web、execute、render 只装客户端。不要让每个 Daemon 副本都启动消息服务。

## 5　宿主验收

| 范围 | 验收条件 |
|---|---|
| 部署入口、站点清单、框架包 | 仅 default 使用 Web 宿主。execute、render 和 script 使用独立的 Daemon 实例。仅 execute 装配 Hangfire Server 和订阅处理器 |
| ZeroMQ 连接模板 | 配置连接时，主清单与连接模板必须存在。仅豁免包内按站点探测的可选扩展。报表宿主均不启动 ZeroQueueServer |
| 部署清单、宿主测试 | 按两种配置测试插件装配、启动和健康端点 |
| Web 代理测试 | 前端站点保留查询参数与后端错误状态。后端不提供首页或静态资源 |
| 管理端、渲染端 | 待接入业务事件并验证发布、接收与处理。执行前复核授权，在渲染端构造 RenderInput。失去报表查看权限时停止交付，重新输出不回查业务库或重算数据范围 |
