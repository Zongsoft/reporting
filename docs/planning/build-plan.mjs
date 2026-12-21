import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import {fileURLToPath} from 'node:url'
import {assigned, location, projects, structureDocument} from './project-plan.mjs'

const root=fileURLToPath(new URL('../../',import.meta.url))
const base=path.join(root,'docs/planning')
const read=file=>fs.readFileSync(path.join(base,file),'utf8').replace(/\r/g,'').trimEnd()
const split=s=>s==='-'?[]:s.split(',')
function rows(file,width){
  const [, ...lines]=read(file+'.psv').split('\n')
  return lines.map((line,i)=>{
    const row=line.split('|')
    assert(row.length===width && row.every(c=>c && c.trim()===c),file+' 第 '+(i+2)+' 行字段有误')
    return row
  })
}
const states=['已完成','部分完成','进行中','已设计','待开发','受阻']
const phases=rows('milestones',5).map(([id,group,title,gate,risk],i)=>{
  assert.equal(id,String(i).padStart(2,'0'))
  return {id,group,title,gate,risk}
})
const byId=new Map(),tasks=[]
const done=t=>t.status==='已完成'
const dateOk=s=>/^\d{4}-\d{2}-\d{2}$/.test(s) && new Date(s).toISOString().startsWith(s)
for(const [id,phase,area,title,deps,scope,check,owners,subdir,status,files,note,date] of rows('tasks',13)){
  const p=phases[+phase]
  assert(p && p.id===phase && phase>=(tasks.at(-1)?.phase??'00'),id+' 的阶段或排序错误')
  assert(/^[A-Z]{1,3}\d{2}$/.test(id) && !byId.has(id),id+' 重号或编号格式错误')
  const depends=split(deps),evidence=split(files)
  assert.equal(new Set(depends).size,depends.length,id+' 重复依赖')
  for(const key of depends)assert(byId.has(key),id+' 的依赖不存在、顺序错误或成环 '+key)
  const pending=depends.filter(key=>!done(byId.get(key)))
  assert(states.includes(status),id+' 未知状态')
  if(status!=='待开发')assert(dateOk(date),id+' 缺少核实日期')
  if(['已完成','部分完成','已设计'].includes(status))assert(evidence.length,id+' 缺少依据')
  if(['受阻','部分完成','进行中'].includes(status))assert(note!=='-',id+' 缺少进展、差距或受阻原因')
  for(const file of evidence){
    assert(!path.isAbsolute(file) && !file.includes('..') && !file.includes('\\') && fs.statSync(path.join(root,file)).isFile(),id+' 路径错误 '+file)
  }
  if(status==='已完成'){
    assert.equal(pending.length,0,id+' 有未完成前置 '+pending)
    assert(evidence.some(f=>/(^|\/)(test|tests|acceptance)\//.test(f)),id+' 须提供产品测试或正式验收记录')
  }
  const names=assigned(id).map(p=>p.kind==='目录'?p.dir:p.name)
  const t={id,phase,area,title,depends,scope,check,owners:split(owners),dir:location(id),names,status,evidence,note,date,pending}
  byId.set(id,t)
  tasks.push(t)
}
for(const p of phases){
  const items=tasks.filter(t=>t.phase===p.id)
  assert(items.length,'空阶段 '+p.id)
  p.total=items.length
  p.done=items.filter(done).length
}
const gates=read('acceptance.md').split('\n').filter(l=>/^\| U\d+ /.test(l)).map(l=>l.slice(1,-1).split('|').map(v=>v.trim()))
assert.deepEqual(gates.map(g=>g[0]),Array.from({length:9},(_,i)=>'U'+(i+1)))
const checks=rows('checks',4).map(([date,scope,result,command])=>{
  assert(dateOk(date) && result!=='-' && command!=='-')
  return {date,scope,result,command}
})
const updated=[...tasks,...checks].map(t=>t.date).sort().at(-1)
const next=tasks.find(t=>t.status==='进行中' && !t.pending.length)??tasks.find(t=>!done(t) && t.status!=='受阻' && !t.pending.length)
const head=['编号','阶段','批次','里程碑','模块','任务','状态','前置任务','未完成前置','实施范围','验收条件','主责','目录','协作','核实日期','依据','实施说明']
const table=tasks.map(t=>{
  const p=phases[+t.phase]
  return [t.id,t.phase,p.group,p.title,t.area,t.title,t.status,t.depends.join(','),t.pending.join(','),t.scope,t.check,t.names[0],t.dir,t.names.slice(1).join('、'),t.date,t.evidence.join('、'),t.note]
})
const csvCell=value=>'"'+value.replaceAll('"','""')+'"'
const csv='\uFEFF'+[head,...table].map(r=>r.map(csvCell).join(',')).join('\n')+'\n'
function mdTable(cols,body){
  return [cols,cols.map(()=>'---'),...body].map(r=>'| '+r.join(' | ')+' |').join('\n')
}
const plan=[
  '# 单人开发计划与里程碑',
  '[用户进度页](../报表服务器-开发计划.html) · [功能清单](报表服务器-功能清单.csv) · [维护方法](README.md) · [工程索引](10-工程目录与程序集规划.md)',
  '由 tasks.psv 与 milestones.psv 生成。最近核实于 '+updated+'。共 '+tasks.length+' 项，已完成 '+tasks.filter(done).length+' 项。建议下一项为 '+(next?next.id+' '+next.title:'暂无可开始任务')+'。',
  '先完成嵌入引擎，再接通目录、运行仓储与交付。阶段表示推荐顺序，前置列表示实际依赖。保留 A 至 R 的编号以便检索，旧日历不作为交期。S01 至 S05 为快照专项，S03 仅完成文件候选交付。',
  '## 阶段验收',
  mdTable(['阶段','里程碑','完成项','退出条件','风险'],phases.map(p=>[p.id,p.title,p.done+'/'+p.total,p.gate,p.risk])),
  ...phases.flatMap(p=>['## '+p.id+'　'+p.title,mdTable(['任务','实施与验收','前置','状态','依据及进展'],tasks.filter(t=>t.phase===p.id).map(t=>[
    t.id+' '+t.title,t.scope+' '+t.check,t.depends.join('、')||'—',t.status+(t.date==='-'?'':' '+t.date),
    [...t.evidence.map(f=>'['+path.basename(f)+'](../../'+f+')'),...(t.note==='-'?[]:[t.note])].join(' · ')||'—'
  ]))]),
  '## 交付验收',read('acceptance.md').split('\n').slice(2).join('\n')
].join('\n\n')+'\n'
const structure=structureDocument(read('structure.md'),mdTable)+'\n'
const payload=JSON.stringify({updated,states,phases,tasks,checks,gates,next:next?.id,projects,head,table}).replaceAll('<','\\u003c')
const html=read('plan.template.html').replace('%%DATA%%',()=>payload)+'\n'
assert(!html.includes('%%'))
const outputs={'报表服务器-功能清单.csv':csv,'06-单人开发计划与里程碑.md':plan,'10-工程目录与程序集规划.md':structure,'../报表服务器-开发计划.html':html}
for(const [name,value] of Object.entries(outputs)){
  if(process.argv.includes('--check'))assert(fs.readFileSync(path.join(base,name),'utf8').replace(/\r/g,'')===value,name+' 需要重新生成')
  else fs.writeFileSync(path.join(base,name),value.replace(/\n/g,'\r\n'))
}
console.log({updated,next:next?.id,count:tasks.length,...Object.fromEntries(states.map(s=>[s,tasks.filter(t=>t.status===s).length]))})
