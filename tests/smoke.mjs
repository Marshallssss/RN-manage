import {checkImports,checkRestore} from './import-recovery.mjs';
import {spawn} from 'node:child_process';
import {mkdtemp} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import assert from 'node:assert/strict';
const data=await mkdtemp(join(tmpdir(),'rn-smoke-'));
const base='http://127.0.0.1:'+Math.floor(35000+Math.random()*15000);
const exe=process.env.RN_TEST_EXE??'artifacts/ReleaseNoteManager/ReleaseNoteManager.exe';
const server=spawn(exe,['--headless'],{windowsHide:true,env:{...process.env,RN_URL:base,RN_DATA:data},stdio:['ignore','ignore','inherit']});
let cookie='';
async function api(path,obj){
 const r=await fetch(base+'/api/'+path,{method:obj?'POST':'GET',headers:{'X-RN-Request':'1',cookie,...(obj instanceof FormData?{}:{'Content-Type':'application/json'})},body:obj instanceof FormData?obj:JSON.stringify(obj)});
 assert.ok(r.ok,path+' '+r.status+' '+(!r.ok?await r.text():''));
 if(r.headers.has('set-cookie'))cookie=r.headers.get('set-cookie').split(';')[0];
 const s=await r.text();return s?JSON.parse(s):null;
}
try{
 for(let i=0;i<100;i++){try{await api('session');break}catch{await new Promise(r=>setTimeout(r,150));}}
 assert.equal((await api('session')).setup,true);
 assert.match(await(await fetch(base)).text(),/id="root"/);
 const u={name:'test',password:crypto.randomUUID()};
 await api('users',u);await api('login',u);
 for(let i=1;i<=3;i++)await api('versions',{name:'SPC00'+i,parent:i===1?null:i-1});
 for(const version of [2,3])await api('items',{version,number:'REQ-7',title:'内部',module:'测试',internal:'敏感',public:'发布说明',tags:[]});
 assert.equal((await api('path?start=1&end=3')).length,2);
 const d={start:1,end:3,customer:'客户 A',items:[{id:1,text:'新增调整'},{id:2,text:'再次修复'}],key:crypto.randomUUID()};
 d.digest=(await api('preview',d)).digest;
 const draftKey=crypto.randomUUID();assert.equal((await api('drafts',{key:draftKey,rev:0,body:d})).rev,1);
 assert.equal((await api('drafts')).length,1);
 const {id}=await api('publish',d);assert.equal((await api('publish',d)).id,id);
 let pdf,workbook;
 for(const ext of ['pdf','docx','xlsx']){
 const r=await fetch(base+'/api/archive/'+id+'/file/'+ext,{headers:{cookie}});
 assert.equal(r.status,200);const blob=await r.blob();assert.ok(blob.size>200);if(ext==='pdf')pdf=blob;if(ext==='xlsx')workbook=blob;}
 const form=new FormData();form.set('file',pdf,'sample.pdf');const hist=await api('history',form);
 const extracted=await api('history/'+hist.id);
 const entries=extracted.filter(i=>i.text.includes('REQ-7'));
 assert.equal(entries.length,2);
 assert.equal(entries[0].page,1);assert.match(entries[1].text,/再次修复/);
 await api('history/'+entries[0].id+'/correct',{description:'人工校订文本',revision:0});
 await assert.rejects(()=>api('history/'+entries[0].id+'/correct',{description:'过期写入',revision:0}));
 const corrected=(await api('history/'+hist.id)).find(i=>i.id===entries[0].id);
 assert.equal(corrected.text,entries[0].text);assert.equal(corrected.corrected,'人工校订文本');
 await api('tags',{name:'禁止公开',color:'#993333',blocked:true});
 await api('labels',{items:[{id:1,rev:1}],tag:1,remove:false});
 assert.equal((await api('query',{include:[1],exclude:[],page:1})).length,1);
 assert.equal((await api('query',{exclude:[1],page:1})).length,1);
 await assert.rejects(()=>api('preview',d));
 await assert.rejects(()=>api('labels',{items:[{id:2,rev:1},{id:1,rev:1}],tag:1,remove:false}));
 assert.equal((await api('query',{include:[1]})).length,1);
 assert.equal((await api('trace/1')).releases[0].description,'新增调整');
 const member={name:'member',password:crypto.randomUUID()};await api('users',member);
 await checkImports(api,data,workbook);
 const backup=await api('backup',{});
 await checkRestore(exe,join(data,'backups',backup.file),pdf);
 await api('logout',{});await api('login',member);await assert.rejects(()=>api('backup',{}));console.log('PASS login, library, repeated ID, publication, three files, PDF reimport, backup');
}finally{server.kill();}
