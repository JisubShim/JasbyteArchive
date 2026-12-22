import { expect, test } from 'vitest';
import { submission } from '../src/lib/submission';

test('only consecutive identical submissions in one form reuse an id',()=>{
  const send = submission();
  const post = {article:{title:'제목',tags:['태그']}};
  const first = JSON.parse(send(post));
  expect(JSON.parse(send(structuredClone(post)))).toEqual(first);
  expect(JSON.parse(send({article:{title:'제목',tags:[]}})).request_id).not.toBe(first.request_id);
  expect(JSON.parse(send(post)).request_id).not.toBe(first.request_id);
  expect(JSON.parse(submission()(post)).request_id).not.toBe(first.request_id);
});
