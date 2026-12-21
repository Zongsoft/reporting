// Copyright (c) Zongsoft Studio. All rights reserved. Licensed under the MIT License.
import {test} from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import vm from 'node:vm'
import {fileURLToPath} from 'node:url'
import {execFileSync} from 'node:child_process'

const cwd=fileURLToPath(new URL('../../',import.meta.url))
const read=f=>fs.readFileSync(path.join(cwd,f),'utf8').replace(/\r/g,'')
const html=read('docs/报表服务器-开发计划.html')
const data=JSON.parse(html.match(/<script id="baseline" type="application\/json">(.+?)<\/script>/s)[1])
const byId=new Map(data.tasks.map(t=>[t.id,t]))

test('生成视图与维护源完全同步',()=>{
  execFileSync(process.execPath,['docs/planning/build-plan.mjs','--check'],{cwd})
  const csv=read('docs/planning/报表服务器-功能清单.csv')
  const encode=row=>row.map(v=>'"'+v.replaceAll('"','""')+'"').join(',')
  assert.equal(csv,'\uFEFF'+[data.head,...data.table].map(encode).join('\n')+'\n')
  assert.equal(data.tasks.length,data.table.length)
  for(const [i,t] of data.tasks.entries()){
    const row=data.table[i]
    assert.equal(row[0],t.id)
    assert.equal(row[6],t.status)
    assert.equal(row[7],t.depends.join(','))
    assert.equal(row[10],t.check)
    assert.equal(row[15],t.evidence.join('、'))
  }
})
test('原清单覆盖与硬依赖次序',()=>{
  const counts=[3,5,5,5,6,10,8,9,6,10,9,9,10,9,6,6,5,6]
  for(const [i,count] of counts.entries())for(let n=1;n<=count;n++){
    const id=String.fromCharCode(65+i)+String(n).padStart(2,'0')
    assert(byId.has(id),id)
  }
  const order=['T03','CP01','CP02','CP03','DS03','CA01','CA02','C04','EX01','EX02','LY01','LY02','RD01','RD02','RN01','S04','S05']
  const requires=(t,id)=>t.depends.includes(id)||t.depends.some(k=>requires(byId.get(k),id))
  for(const [i,id] of order.entries())if(i)assert(requires(byId.get(id),order[i-1]),id)
  for(const t of data.tasks)if(t.status==='已完成'){
    assert.equal(t.pending.length,0,t.id)
    assert(t.evidence.length>0,t.id)
  }
  if(data.next){
    const next=byId.get(data.next)
    assert.equal(next.pending.length,0)
    assert(!['已完成','受阻'].includes(next.status))
  }
})
test('离线页面无远程依赖和私有状态覆盖',()=>{
  assert.doesNotMatch(html,/<script[^>]+src=|<link[^>]+href=|localStorage|sessionStorage|fetch\(/)
  new vm.Script(html.match(/<script>([\s\S]+?)<\/script>/)[1])
  for(const p of data.phases){
    const items=data.tasks.filter(t=>t.phase===p.id)
    assert.equal(p.total,items.length)
    assert.equal(p.done,items.filter(t=>t.status==='已完成').length)
  }
  assert.equal(data.gates.length,9)
})
test('保留文档、实验及样本的本地链接有效',()=>{
  const files=fs.readdirSync(path.join(cwd,'docs'),{recursive:true})
    .filter(f=>f.endsWith('.md')&&!/(^|[\\/])(bin|obj)[\\/]/.test(f)).map(f=>path.join('docs',f))
  const missing=[]
  for(const f of [...files,'AGENTS.md','README.md','README.zh-Hans.md','docs/evaluation/report-boundaries.html']){
    const s=read(f).replace(/^\x60\x60\x60[^\n]*\n[\s\S]*?^\x60\x60\x60\s*$/gm,'')
    for(const m of s.matchAll(/\]\(([^)]+)\)|href="([^"]+)"/g)){
      const u=(m[1]||m[2]).split('#')[0]
      if(!u||/^[a-z]+:/i.test(u))continue
      if(!fs.existsSync(path.resolve(cwd,path.dirname(f),decodeURIComponent(u))))missing.push(f+' -> '+u)
    }
  }
  assert.deepEqual(missing,[])
})
