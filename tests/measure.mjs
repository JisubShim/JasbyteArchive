import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { crc32, deflateSync } from 'node:zlib';
import { request } from '@playwright/test';
import { withServer } from './server.mjs';

const round = n=>Number(n.toFixed(2));
const sum = values=>values.reduce((a,b)=>a+b,0);
const percentile = (values,p)=>values.toSorted((a,b)=>a-b)[Math.ceil(values.length*p)-1];
const report = (name,values)=>console.log(name,JSON.stringify(values));

function samplePng(seed) {
  const int = n=>{const bytes = Buffer.alloc(4); bytes.writeUInt32BE(n); return bytes;};
  function chunk(type,data) {
    const payload = Buffer.concat([Buffer.from(type),data]);
    return Buffer.concat([int(data.length),payload,int(crc32(payload))]);
  }
  const width = 128, stride = width*4+1;
  const rows = Buffer.alloc(stride*width);
  for (let i=0;i<rows.length;i++) if (i%stride) rows[i]=(i*seed+i%17)&255;
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
    chunk('IHDR',Buffer.concat([int(width),int(width),Buffer.from([8,6,0,0,0])])),
    chunk('IDAT',deflateSync(rows)),chunk('IEND',Buffer.alloc(0))]);
}

async function run({url,root,metrics},work) {
  const client = await request.newContext({baseURL:url+'/api/v1/', maxRedirects:0});
  try {
    const {csrf_token} = await (await client.get('session')).json();
    async function send(path,method='GET',data,revision) {
      const headers = {Origin:url,'X-CSRF-Token':csrf_token};
      if (revision) headers['If-Match'] = '"'+revision+'"';
      if (Buffer.isBuffer(data)) headers['Content-Type']='image/png';
      const response = await client.fetch(path,{method,headers,data});
      assert(response.ok(),method+' '+path+' '+response.status());
      return response.headers()['content-type'].startsWith('image/png') ? response.body() : response.json();
    }
    async function sample(name,action,count=1) {
      const before = await metrics();
      const times = [];
      let result;
      for (let i=0;i<count;i++) {
        const start = performance.now();
        result = await action(i);
        times.push(performance.now()-start);
      }
      const {cpu,scans,waits,copies} = await metrics();
      if (name.startsWith('download-')) assert.equal(copies,count,'one conversion per requested image');
      if (name.startsWith('linked-')) assert.equal(scans.length,count,'one inventory scan per request');
      const repeated = times.slice(1);
      report(name,{first:round(times[0]),n:repeated.length,...(repeated.length && {
        median:round(percentile(repeated,.5)),p95:round(percentile(repeated,.95))}),
        elapsed:round(sum(times)),cpu:round(cpu-before.cpu),copies,scans:scans.length,
        scanMs:round(sum(scans)),waitMs:round(sum(waits)),maxWait:round(Math.max(0,...waits))});
      return result;
    }
    const note = await send('documents','POST',{title:'sample',body:'기준'});
    const id = randomUUID(), path = 'blog/drafts/'+id;
    const draft = await send('blog/drafts','POST',{id,sources:[{id:note.id,revision:note.revision}]});
    await work({send,root,note,draft,path,sample});
  } finally { await client.dispose(); }
}

async function links({send,note,sample}) {
  const path = 'documents/'+note.id;
  let created = 0;
  for (const count of [0,1,21]) {
    while (created<count) {
      await send('documents','POST',{title:'source '+(++created),body:'[label](#jasbyte-note-'+note.id+')'});
    }
    const result = await sample('linked-'+count,()=>send(path),6);
    assert.equal(result.connections.backlinks.total,count);
    if (count>20) {
      const last = await sample('linked-page-2',()=>send(path+'/backlinks?page=2','GET',undefined,note.revision),6);
      assert.equal(last.items.length,1);
    }
  }
}

async function records({send,root,note,draft,path,sample}) {
  const content = {...draft.content,title:'준비본',body:'예문'};
  const {revision} = await send(path,'PUT',content,draft.revision);
  const {prepare_id} = await send(path+'/prepare','POST',{},revision);
  await send(path+'/export','POST',{prepare_id,request_id:randomUUID(),rights_checked:true,sensitive_checked:true},revision);
  for (let i=1;i<=2;i++) await send('documents','POST',{body:'짧은 기록 '+i});
  const notes = join(root,'vault','notes');
  const original = readFileSync(join(notes,'sample.md'),'utf8');
  const body = '동시성 인덱스 ' + '합성 기록으로 검색과 원본 확인 비용을 측정한다. '.repeat(58);
  for (const size of [3,1000]) {
    if (size===1000) {
      let bytes=0;
      for (let i=3;i<size;i++) {
        const title = 'test-'+i;
        const source = original.replace(note.id,randomUUID()).replace('sample',title).replace('기준',body);
        bytes+=Buffer.byteLength(source);
        writeFileSync(join(notes,title+'.md'),source,{flag:'wx'});
      }
      report('bytes/file',round(bytes/997));
      const state = await sample('rebuild',()=>send('index/rebuild','POST'));
      assert.equal(state.count,1000);
      assert.equal(state.issues.length,0);
      const results = await sample('search',()=>send('search?q='+encodeURIComponent('동시성 인덱스')),31);
      assert.equal(results.total,997);
      await sample('list',()=>send('documents?limit=20'),16);
    }
    const detail = ()=>send('documents/'+note.id);
    await sample('detail-'+size,detail,11);
    await sample('draft-'+size,()=>send(path),11);
    await sample('history-'+size,()=>send('blog/publications'),11);
    await sample('concurrent-'+size,()=>Promise.all([detail(),detail(),detail()]));
  }
}

async function images({send,draft,path,sample},count) {
  const content = {...draft.content,title:'이미지 검토',body:''};
  for (let i=1;i<=count;i++) {
    const image = randomUUID();
    const asset = await send(path+'/images/'+image,'PUT',samplePng(i),draft.revision);
    content.images.push({...asset,alt:'설명 '+i});
    content.body+='![사진](../assets/'+draft.id+'/'+image+'.png)\n';
  }
  const {revision} = await send(path,'PUT',content,draft.revision);
  const prepared = await sample('prepare-'+count,()=>send(path+'/prepare','POST',{},revision));
  assert.equal(prepared.image_ids.length,count);
  const result = await sample('export-'+count,()=>send(path+'/export','POST',{
    prepare_id:prepared.prepare_id,request_id:randomUUID(),rights_checked:true,sensitive_checked:true
  },revision));
  assert.deepEqual(result.output,prepared.public);
  await sample('download-'+count,async i=>{
    const png = await send(path+'/exports/'+result.export_id+'/images/'+(i+1));
    assert.equal(png.readUInt32BE(0),0x89504e47);
  },count);
  const history = 'blog/publications/'+result.publication_id;
  const current = await send(history);
  await send(history+'/confirm','POST',{action:'publish',request_id:randomUUID(),verified:true,
    export_id:result.export_id,same:true,replaced:true,url:'https://velog.io/@sample/measure'},current.revision);
  const list = await sample('published-'+count,()=>send('blog/publications'));
  assert.equal(list.items[0].changed,false);
}

for (const count of [1,5,20]) await withServer(host=>run(host,ctx=>images(ctx,count)),true);
await withServer(host=>run(host,links),true);
await withServer(host=>run(host,records),true);
