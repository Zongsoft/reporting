import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
const read = name=>readFileSync(new URL('./'+name+'.psv',import.meta.url),'utf8').trim().split(/\r?\n/).slice(1).map(row=>row.split('|'))
const split=s=>s==='-'?[]:s.split(',')
export const projects=read('projects').map(row=>{
  assert(row.length===6 && row.every(Boolean),row.join('|'))
  const [key,group,name,dir,refs,responsibility]=row
  const kind=group==='目录'?'目录':group==='前端'?'Web':group==='外部接入'?'外部':group.endsWith('测试')?'测试':'.NET'
  return {key,group,name,dir,kind,refs:split(refs),responsibility}
})
const map=new Map(projects.map(p=>[p.key,p]))
export const project=k=>{assert(map.has(k),'未知项目 '+k);return map.get(k)}
const tasks=read('tasks')
const mapped=tasks.map(([id,,,,,,,owners,dir])=>[id,owners,dir])
const links=new Map(mapped.map(([id,r])=>[id,split(r)]))
export const assigned=id=>links.get(id).map(project)
function unique(list,msg){assert.equal(new Set(list).size,list.length,msg)}
for(const k of ['key','dir','name'])unique(projects.map(p=>p[k].toLowerCase()),'重复 '+k)
unique(mapped.map(row=>row[0]),'任务分配重复')
for(const [id,keys] of links){
  unique(keys,id+' 重复分配')
  assert(keys.length>0,id+' 缺主项目')
  for(const k of keys)project(k)
}
const reachable=(key,path=[])=>{
  assert(!path.includes(key),'引用闭环 '+[...path,key].join(' -> '))
  const p=project(key)
  return new Set(p.refs.flatMap(k=>[k,...reachable(k,[...path,key])]))
}
const allowOnly=(key,allowed)=>{
  for(const k of reachable(key))assert(allowed.includes(k),project(key).name+' 不应传递依赖 '+project(k).name)
}
for(const p of projects){
  assert((p.kind==='外部'?/^外部\/[\u4e00-\u9fff]+$/:/^[a-zA-Z0-9_.\/-]+$/).test(p.dir) && !p.dir.split('/').some(s=>['..','.',''].includes(s)))
  assert([...links.values()].some(keys=>keys.includes(p.key)),'未分配任务 '+p.key)
  unique(p.refs,p.key+' 重复引用')
  for(const ref of p.refs){
    const dep=project(ref)
    assert.equal(p.kind==='Web',dep.kind==='Web','前后端只通过协议协作')
    assert(!['目录','测试','外部'].includes(dep.kind),p.key+' 非法依赖 '+ref)
    assert(dep.group!=='宿主','禁止引用宿主 '+ref)
  }
  if(p.kind==='目录')assert.equal(p.refs.length,0)
  reachable(p.key)
}
for(const k of ['core','web'])allowOnly(k,[])
allowOnly('adapter',['core'])

for(const p of projects){
 p.taskIds=[...links].filter(([,keys])=>keys.includes(p.key)).map(([id])=>id)
 p.users=projects.filter(q=>q.refs.includes(p.key)).map(q=>q.key)
}
const subdirs=new Map(mapped.map(([id,,dir])=>{
 assert(dir==='-' || /^[a-zA-Z0-9]+(\/[a-zA-Z0-9]+)*$/.test(dir),'目录错误 '+id)
 return [id,dir==='-'?'':'/'+dir]
}))
export const location=id=>assigned(id)[0].dir+subdirs.get(id)
// The engineering guide and the offline task picker use the same primary assignments.
function attachSections(key,source){
 const owner=project(key)
 const primary=mapped.filter(([,keys])=>split(keys)[0]===key)
 owner.sections=read(source).map(row=>{
  assert(row.length===4 && row.every(Boolean),'目录定义错误 '+row.join('|'))
  const [dir,title,scope,types]=row
  assert(dir==='-' || /^[A-Z][a-zA-Z]+$/.test(dir),'目录名 '+dir)
  const taskIds=primary.filter(([,,path])=>path.split('/')[0]===dir).map(([id])=>id)
  assert(taskIds.length,'目录尚未分配任务 '+dir)
  const label=dir==='-'?'src/（根目录）':dir+'/'
  return {dir,label,title,scope,types,taskIds}
 })
 unique(owner.sections.map(s=>s.dir.toLowerCase()),'重复目录 '+owner.dir)
 assert.deepEqual(owner.sections.flatMap(s=>s.taskIds).sort(),primary.map(([id])=>id).sort(),'存在未归类的任务 '+owner.dir)
}
attachSections('core','core')
attachSections('render','rendering')
// A Web plugin belongs to the implementation that owns its API.
for(const owner of projects.filter(p=>p.kind==='.NET')){
 let expected=owner.key==='core'?[]:['core']
 if(owner.group==='接口插件'){
  const implementation=projects.find(p=>p.kind==='.NET' && p.dir.endsWith('/src') && p.dir.slice(0,-3)+'api/src'===owner.dir)
  assert(implementation && implementation.key!=='core' && implementation.group!=='接口插件',owner.name+' 缺少对应的实现项目')
  assert.equal(owner.name,implementation.name+'.Web')
  expected=[implementation.key]
 }
 assert.deepEqual(owner.refs,expected,owner.name+' 编译依赖')
 assert(owner.dir.endsWith('/src') && /^Zongsoft\.Reporting(\.|$)/.test(owner.name),owner.name)
 owner.plugins=owner.refs.map(k=>project(k).name)
}
for(const p of projects.filter(p=>p.kind==='测试')){
 if(p.group==='集成测试'){
  assert.equal(p.key,'itest')
  assert.equal(p.dir,'rendering/integration/test')
  assert.deepEqual(p.refs,['render','outhtml','outcsv','storage'])
  continue
 }
 const owner=projects.find(q=>q.dir===p.dir.replace(/\/test$/,'/src'))
 assert(owner && p.name===owner.name+'.Tests',p.name+' 测试归属错误')
 assert.deepEqual(p.refs,[owner.key],p.name+' 应只直接引用被测项目')
}
assert.equal(project('storage').name,'Zongsoft.Reporting.Storages')
for(const key of ['storage','render']){
 const api=project(key+'api')
 assert.equal(api.group,'接口插件')
 assert.deepEqual(api.refs,[key])
 assert.equal(project(api.key+'test').dir,api.dir.replace(/\/src$/,'/test'))
}

export function structureDocument(overview,table){
 for(const key of ['core','render']){
  const marker='<!-- '+key+'-index -->'
  assert(overview.includes(marker),'缺少目录索引 '+key)
  const index=table(['目录','职责','边界','代表类型','主责任务'],project(key).sections.map(s=>[s.label,s.title,s.scope,s.types,s.taskIds.join('、')]))
  overview=overview.replace(marker,()=>index)
 }
 const out=[overview,'## 6　项目与依赖索引','表中均为规划位置。只列报表产品内部的编译依赖及运行时插件依赖，框架和第三方包由实际使用方引用。外部标记表示仓库以外的交付职责。扩展插件各自配套 test 和解决方案。']
 const labels=p=>p.refs.map(k=>project(k).name).join('、')||'无'
 out.push(table(['计划位置','项目或包','编译依赖或包引用','插件清单依赖'],projects.filter(p=>p.kind!=='目录').map(p=>[p.dir,p.name,labels(p),p.plugins? (p.plugins.join('、')||'无'):'不适用'])))
 out.push('## 7　按任务查找负责位置','按正式计划排序。任务的验收状态由 tasks.psv 统一维护。外部位置不在本仓库创建。')
 out.push(table(['编号与任务','主要修改位置','协作项目或目录'],tasks.map(([id,,,title])=>[id+' '+title,location(id),assigned(id).slice(1).map(p=>p.kind==='目录'?p.dir:p.name).join('、')||'—'])))
 return out.join('\n\n')
}
