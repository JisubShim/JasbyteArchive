import { execFileSync } from 'node:child_process';
import { lstatSync, readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';

const git = (args,input)=>execFileSync('git',args,{encoding:'utf8',input}).split('\0').filter(Boolean);
const samples = [
  'blog/candidates.json','blog/drafts/sample.md','blog/assets/id/sample.png',
  'blog/publications/sample.json','integrity/known-notes.json','docs/portfolio/sample.md',
  'vault/notes/sample.md','backups/sample.zip','trash/id/sample.md','index/archive.sqlite3',
  'logs/server.log','.env','docs/progress.md','specs/sample/spec.md',
];
const pages = ['frontend/src/pages/blog/index.astro','frontend/src/pages/blog/edit.astro'];
const ignored = git(['check-ignore','--no-index','-z','--stdin'],[...samples,...pages,''].join('\0'));
if (samples.some(p=>!ignored.includes(p)) || pages.some(p=>ignored.includes(p)))
  throw new Error('개인 경로 또는 블로그 소스 제외 규칙을 확인하세요.');

const files = git(['ls-files','-z']);
if (!pages.every(p=>files.includes(p))) throw new Error('블로그 페이지가 Git에 없습니다.');
if (git(['ls-files','-ci','--exclude-per-directory=.gitignore','-z']).length ||
    files.some(p=>/^(?:blog\/(?:drafts\/|assets\/|publications\/|candidates\.json$)|docs\/portfolio\/|integrity\/)/i.test(p)))
  throw new Error('제외 대상 파일이 추적되고 있습니다.');

function verify(path,dist) {
  const stat = lstatSync(path);
  if (!stat.isFile()) throw new Error('검사 대상이 일반 파일이 아닙니다.');
  if (dist && /\.(?:md|env|sqlite3?|db|jsonl|zip|log|map)$/i.test(path))
    throw new Error('정적 화면에 허용되지 않는 파일이 있습니다.');
  const text = readFileSync(path,'utf8');
  if (/[A-Za-z]:[\\/]Users[\\/]|-----BEGIN (?:[A-Z]+ )?PRIVATE KEY-----|sk-[a-zA-Z0-9_-]{35,}/i.test(text) ||
      (dist && /fixture-marker|private-source-marker/.test(text)))
    throw new Error('개인 경로나 키 또는 테스트 표식을 확인하세요.');
}

function inspect(folder) {
  if (!lstatSync(folder).isDirectory()) throw new Error('정적 화면 경로가 잘못되었습니다.');
  let count = 0;
  for (const entry of readdirSync(folder,{withFileTypes:true})) {
    const path = join(folder,entry.name);
    if (entry.isDirectory()) count += inspect(path);
    else { verify(path,true); count++; }
  }
  return count;
}
for (const path of files) verify(path,false);
const count = inspect('frontend/dist');
if (!count) throw new Error('정적 화면이 비어 있습니다.');
console.log('Public files checked:',files.length,'Static files checked:',count);
