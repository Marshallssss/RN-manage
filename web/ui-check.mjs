import { chromium } from '@playwright/test';
import {spawn} from 'node:child_process';
import {mkdtemp} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join,resolve} from 'node:path';
import assert from 'node:assert/strict';
const data=await mkdtemp(join(tmpdir(),'rn-browser-'));
const port=40000+Math.floor(Math.random()*10000),url='http://127.0.0.1:'+port;
const server=spawn(resolve('../artifacts/ReleaseNoteManager/ReleaseNoteManager.exe'),['--headless'],{env:{...process.env,RN_DATA:data,RN_URL:url},windowsHide:true,stdio:'ignore'});
let browser;
try{
 for(let i=0;i<100;i++){try{await fetch(url+'/api/session');break}catch{await new Promise(r=>setTimeout(r,120))}}
 browser=await chromium.launch({channel:'msedge',headless:true});
 const page=await browser.newPage();const outside=[];
 page.on('request',r=>{if(!r.url().startsWith(url))outside.push(r.url())});
 await page.goto(url);await page.getByLabel('账号',{exact:true}).fill('tester');
 await page.getByLabel('密码',{exact:true}).fill(crypto.randomUUID());await page.getByRole('button',{name:'创建并进入'}).click();
 await page.getByRole('heading',{name:'全量需求库'}).waitFor();
 for(const [w,h] of [[1366,768],[1920,1080]]){
 await page.setViewportSize({width:w,height:h});
 for(const name of ['全量需求库','升级 RN','发布归档','历史 PDF','数据导入']){
 await page.getByRole('navigation').getByRole('button',{name,exact:true}).click();
 await page.getByRole('heading',{name,exact:true}).waitFor();assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));}
 }
 assert.deepEqual(outside,[]);console.log('PASS Edge: login, five pages at two resolutions, no external requests');
}finally{await browser?.close();server.kill();}
