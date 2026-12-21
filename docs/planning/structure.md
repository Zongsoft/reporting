# 工程目录与程序集规划

这里列出目标结构。公共库、存储、排版及后两个模块的 Web 项目已有源码和测试，其余扩展按计划落地。落地时按功能增加源码和测试，驱动、格式和客户交付分别演进。先读 [实施顺序](06-单人开发计划与里程碑.md)，再按下方索引查找主责模块。

## 1　仓库与模块

```text
reporting/
├─ docs/                       面向使用者的开发计划 HTML
│  ├─ design/                  当前规则、实现说明与设计依据
│  ├─ planning/                任务数据、验收记录和生成脚本
│  └─ evaluation/              内部试验和样本
├─ core/                       Zongsoft.Reporting
│  ├─ src/                     模型、契约、基类、工具与通用服务
│  └─ test/                    领域规则、格式、依赖与契约测试
├─ storages/                   Zongsoft.Reporting.Storages
│  ├─ src/                     系统仓储、数据映射与运行脚本
│  ├─ test/                    事务、租约与跨库一致性
│  ├─ api/                     Zongsoft.Reporting.Storages.Web 与测试
│  └─ database/                各数据库安装与升级脚本
├─ rendering/                  Zongsoft.Reporting.Rendering
│  ├─ src/                     组件、度量和分页
│  ├─ test/                    排版与分页回归
│  ├─ api/                     Zongsoft.Reporting.Rendering.Web 与测试
│  ├─ providers/html/          页面提供程序
│  └─ exporters/               pdf、spreadsheet、csv 等
├─ data/drivers/               mysql、http 等单源适配插件
├─ channels/smtp/              可选邮件投递插件
├─ externals/scripting/         可选的受限脚本插件
├─ web/                        独立前端、浏览器测试和静态部署配置
├─ hosting/                    启动、装配、打包、跨进程测试
│  ├─ web/default/             Web 宿主
│  ├─ daemon/                  可复用的 Daemon 启动工程
│  ├─ packages                 框架包清单
│  ├─ .deploy/                 .shared 和 default 站点方案
│  └─ test/
└─ build.cake                  编译、测试及生成插件包
```

每个模块维护自己的解决方案。Web 项目与测试分别放在所属实现模块的 api/src、api/test，与实现一同纳入模块解决方案。根解决方案汇总所有已创建的项目。测试目录随被测代码，宿主集成测试归 hosting/test，浏览器测试归 web/tests。公共构建选项、依赖版本和打包规则分别由 Directory.Build.props、Directory.Packages.props、Directory.Build.targets 统一维护。交付批次不决定项目名、部署目录和启动入口。

## 2　公共库

`core/src` 下的类型都编译到 Zongsoft.Reporting.dll。下表按命名空间列出主责，默认实现仅按调用需要公开。模块与移植边界见[架构](../design/07-报表服务器架构与扩展契约.md)。

<!-- core-index -->

## 3　排版与输出

`rendering/src` 负责将组件转换为可复用的物理页面。公共库负责分派，HTML 和 PDF 使用分页结果，明细 XLSX 和 CSV 可直接读取授权记录。各格式只编译引用报表公共库及所需的外部库。

<!-- render-index -->

## 4　系统存储与 Web

`Zongsoft.Reporting.Storages` 复用 Zongsoft.Data，在一个插件中实现目录、发布、授权、运行和订阅的持久化。一个部署使用独立的管理库访问器。SQLite、MySQL 和 PostgreSQL 的映射及脚本随插件维护。测试时可在进程内替换为内存仓储。

`storages/api/src` 和 `rendering/api/src` 分别承载目录管理与查看导出入口。每个 Web 工程直接引用自己的实现层，`.plugin` 声明同名模块依赖，测试只直接引用被测 Web 工程。后续新增 API 也随具体实现模块维护。

## 5　部署与前端

| 角色 | 装配与边界 |
|---|---|
| default | 同站点装配 Storages.Web 和 Rendering.Web 及其实现，配置身份与计划客户端，按需启用交互取数。后台渲染工作器仅在 render 启用 |
| execute | 系统存储、后台执行、业务来源、Hangfire Server、订阅处理器和投递通道 |
| render | 公共库、渲染工作器和输出插件，按需加载排版器，只读已核实的本次版面、资源和获准结果 |
| script | 可选的隔离计算进程，缺少隔离条件时关闭 |

两个启动工程不编译引用产品插件。前端 app、client、model、ui 提供入口、协议、模型和通用交互。catalog、designer、viewer、jobs、inbox、analysis、boards 按功能划分。前端独立部署，后端只提供 API。宿主选择具体驱动和作业存储，系统存储不从业务驱动列表推导。详见 [站点和事件](../design/15-Web站点与进程间事件设计.md)。

客户代码、模板、指标映射和品牌资源由接入方仓库维护。Zongsoft 只保存中性样例与契约测试。
