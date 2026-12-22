import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync, copyFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { test } from 'node:test';

test('a built marker or forced personal path fails the public check without printing contents',()=>{
  const cwd = mkdtempSync(join(tmpdir(),'jasbyte-boundary-'));
  const write = (file,body)=>{
    const path = join(cwd,file);
    mkdirSync(dirname(path),{recursive:true});
    writeFileSync(path,body);
  };
  const git = (...args)=>execFileSync('git',args,{cwd,stdio:'pipe'});
  const check = ()=>spawnSync(process.execPath,[resolve('tests/check-public.mjs')],{cwd,encoding:'utf8'});
  try {
    git('init','-q');
    copyFileSync('.gitignore',join(cwd,'.gitignore'));
    for (const page of ['index','edit']) write('frontend/src/pages/blog/'+page+'.astro','test');
    git('add','--','.gitignore','frontend/src');
    write('frontend/dist/index.html','sample');
    assert.equal(check().status,0);
    write('frontend/dist/index.html','fixture-marker-private-example');
    const result = check();
    assert.equal(result.status,1);
    assert.doesNotMatch(result.stderr+result.stdout,/fixture-marker-private-example/);
    write('frontend/dist/index.html','sample');
    write('blog/drafts/sample.md','test');
    git('add','-f','--','blog/drafts/sample.md');
    assert.equal(check().status,1);
  } finally { rmSync(cwd,{recursive:true,force:true}); }
});
