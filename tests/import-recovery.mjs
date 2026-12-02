import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {readFile,writeFile,mkdtemp} from 'node:fs/promises';
import {join} from 'node:path';
import {tmpdir} from 'node:os';
import {DatabaseSync} from 'node:sqlite';
import {createHash} from 'node:crypto';

export async function checkImports(api, data, workbook) {
  const sheet = join(data,'fixture.xlsx');
  await writeFile(sheet,Buffer.from(await workbook.arrayBuffer()));
  const patch = `
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::Open($env:RN_FIXTURE,'Update')
    try {
      $entry=$zip.Entries | Where-Object FullName -Match 'worksheets/sheet1.xml$'
      $writer=[IO.StreamWriter]::new($entry.Open())
      try {
        $writer.BaseStream.SetLength(0)
        $writer.Write('<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>合入版本</t></is></c><c r="B1" t="inlineStr"><is><t>标题</t></is></c></row><row r="2"><c r="A2" t="inlineStr"><is><t>SPC002</t></is></c><c r="B2" t="inlineStr"><is><t>Excel fixture</t></is></c></row></sheetData></worksheet>')
      } finally {$writer.Dispose()}
    } finally {$zip.Dispose()}`;
  const proc=spawnSync('powershell.exe',['-NoProfile','-NonInteractive','-EncodedCommand',Buffer.from(patch,'utf16le').toString('base64')],{env:{...process.env,RN_FIXTURE:sheet},windowsHide:true});
  assert.equal(proc.status,0,String(proc.stderr));
  const legacy=join(data,'legacy.sqlite');
  const db=new DatabaseSync(legacy);
  try {db.exec(`
    CREATE TABLE items(id INTEGER,title TEXT,description TEXT);
    CREATE TABLE versions(id INTEGER,name TEXT);
    CREATE TABLE version_items(item_id INTEGER,version_id INTEGER,inherited_from INTEGER);
    CREATE TABLE tags(id INTEGER,name TEXT);
    CREATE TABLE item_tags(item_id INTEGER,tag_id INTEGER);
    INSERT INTO versions VALUES(1,'SPC002');
    INSERT INTO items VALUES(1,'Legacy fixture','legacy description');
    INSERT INTO version_items VALUES(1,1,NULL);
  `);}finally{db.close();}
  for(const [kind,path] of [['xlsx',sheet],['legacy',legacy]]){
    const form=new FormData();form.set('file',new Blob([await readFile(path)]),kind==='xlsx'?'sample.xlsx':'legacy.sqlite');
    const route='import/'+kind+'/';
    const preview=await api(route+'preview',form);
    assert.equal(preview.eligible,1);form.set('hash',preview.hash);
    await api(route+'commit',form);await api(route+'commit',form);
    assert.equal((await api(route+'preview',form)).eligible,0);
  }
}

export async function checkRestore(exe,backup,originalPdf){
  const root=await mkdtemp(join(tmpdir(),'rn-restored-'));
  const proc=spawnSync(exe,['--restore',backup,'--confirm'],{env:{...process.env,RN_DATA:root},windowsHide:true});
  assert.equal(proc.status,0,String(proc.stderr));
  const restored=new DatabaseSync(join(root,'rn.sqlite'),{readOnly:true});
  try{
    assert.equal(restored.prepare('SELECT COUNT(*) n FROM requirements').get().n,4);
    const row=restored.prepare("SELECT body FROM release_files WHERE format='pdf' AND release=1").get();
    const digest=b=>createHash('sha256').update(b).digest('hex');
    assert.equal(digest(row.body),digest(Buffer.from(await originalPdf.arrayBuffer())));
  }finally{restored.close();}
}
