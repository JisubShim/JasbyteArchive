import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { once } from 'node:events';
import { existsSync } from 'node:fs';

export async function withServer(use, measure = false) {
  const dll = 'backend/JasbyteArchive.TestHost/bin/Debug/net10.0/JasbyteArchive.TestHost.dll';
  const child = spawn('dotnet', [dll, ...(measure ? ['--measure'] : [])], {
    windowsHide:true, stdio:['pipe','pipe','inherit'],
  });
  const exited = once(child,'exit');
  const lines = createInterface({input:child.stdout})[Symbol.asyncIterator]();
  async function read() {
    const timeout = setTimeout(()=>child.kill(),15000);
    try {
      const {value,done} = await lines.next();
      if (done) throw new Error('테스트 서버 응답을 확인할 수 없습니다.');
      return JSON.parse(value);
    } finally { clearTimeout(timeout); }
  }
  let root;
  try {
    const host = await read();
    root = host.root;
    if (!/^http:\/\/127\.0\.0\.1:\d+$/.test(host.url) || new URL(host.url).port === '8000')
      throw new Error('잘못된 테스트 주소');
    await use({...host,metrics:()=>{ child.stdin.write('metrics\n'); return read(); }});
  } finally {
    child.stdin.end();
    const timeout = setTimeout(()=>child.kill(),10000);
    try {
      const [code] = await exited;
      if (code !== 0 || (root && existsSync(root))) throw new Error('테스트 서버 종료와 자료 정리를 확인하세요.');
    } finally { clearTimeout(timeout); }
  }
}
