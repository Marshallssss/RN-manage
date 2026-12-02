import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {mkdtempSync,readdirSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {DatabaseSync} from 'node:sqlite';

const root=mkdtempSync(join(tmpdir(),'rn-schema-'));
const backups=join(root,'backups');
const file=join(root,'rn.sqlite');
function start(){
  const run=spawnSync(process.env.RN_TEST_EXE??'artifacts/ReleaseNoteManager/ReleaseNoteManager.exe',['--check-schema'],{
    env:{...process.env,RN_DATA:root,RN_BACKUPS:backups},windowsHide:true,timeout:15000});
  assert.ifError(run.error);
  return run.status;
}
function inspect(file,fn){
  const db=new DatabaseSync(file);
  try{return fn(db);}finally{db.close();}
}
function version(db){return db.prepare('PRAGMA user_version').get().user_version;}
assert.equal(start(),0);
inspect(file,db=>{
  db.exec("INSERT INTO versions(name) VALUES('SPC001'); PRAGMA user_version=0; DROP INDEX by_version");
});
assert.equal(start(),0);
const [backup]=readdirSync(backups);
inspect(join(backups,backup),db=>{
  assert.equal(version(db),0);
  assert.equal(db.prepare('SELECT name FROM versions').get().name,'SPC001');
});
assert.equal(start(),0);
assert.equal(readdirSync(backups).length,1);
inspect(file,db=>{
  assert.equal(version(db),2);
  db.exec('PRAGMA user_version=0; DROP INDEX by_version; DROP INDEX by_number; CREATE TABLE by_number(id INTEGER)');
});
assert.notEqual(start(),0);
inspect(file,db=>{
  assert.equal(version(db),0);
  assert.equal(db.prepare("SELECT count(*) n FROM sqlite_schema WHERE name='by_version'").get().n,0);
  assert.equal(db.prepare('SELECT name FROM versions').get().name,'SPC001');
  db.exec('PRAGMA user_version=3');
});
assert.notEqual(start(),0);
inspect(file,db=>assert.equal(version(db),3));
assert.equal(readdirSync(backups).length,2);
console.log('PASS pre-upgrade backup, version guard, transaction rollback and data preservation');
