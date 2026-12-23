import { describe, expect, it } from 'vitest';
import { mappedBody, readUploads } from '../src/lib/velogMapping';
import type { Output } from '../src/lib/draftReview';

const root = 'https://velog.velcdn.com/images/';
const first = root+'demo/post/abc/image.png';
const second = root+'demo/post/xyz/image.png';
const marker = '[이미지 01 삽입 — 그래프]';
const prefix = '~~~\n'+marker+'\n~~~\n📌\n\n';
const place = {start:prefix.length,end:prefix.length+marker.length,number:1,center:true,width:'500px'};
const post:Output = {
  title:'검토',tags:[],links:[],body:prefix+marker+'\n## 다음',
  images:[{number:1,alt:'A "B" & <3',uses:['본문 6행']}],placements:[place],
};

describe('Velog upload list',()=>{
  it('accepts adjacent image Markdown and direct URLs without trusting pasted labels',()=>{
    expect(readUploads('![ignored]('+second+')![]('+first+')\r\n',2)).toEqual([second,first]);
    expect(readUploads(first+'\n\n'+second,2)).toEqual([first,second]);
    expect(readUploads('![x]('+first+')\n'+second,2)).toEqual([first,second]);
  });

  it('rejects malformed, mixed, duplicated and incomplete lists without selecting a subset',()=>{
    for (const text of ['본문\n'+first,first+'?token=abc',first+'#foo','<img src="'+first+'">',
      first.replace('https','http'),first.replace('com','com.evil.test'),first.replace('com','com:443'),
      first.replace('velog.','name@velog.'),first.replace('images/','assets/'),first+'%22',first+'%00',
      root+'x/../y',root+'%2e%2e/x',root+'a//b',root+'a/%252f',root+'a%2Fb',root+'a/%ff',
      first+'\\a',first+'")',first+' onclick=foo',root+'a'.repeat(2049),'![]('+first+')extra'])
      expect(()=>readUploads(text,1),text).toThrow();
    expect(()=>readUploads(first,2)).toThrow(/2장/);
    expect(()=>readUploads(first+'\n'+second,1)).toThrow(/1장/);
    expect(()=>readUploads(first+'\n'+first.replace('demo','%64emo'),2)).toThrow(/중복/);
  });
});

describe('approved replacements',()=>{
  it('keeps code and paragraphs intact, restores placement and escapes the reviewed description',()=>{
    expect(mappedBody(post,[first],[place])).toBe(prefix+'<p align="center"><img src="'+first+
      '" width="500" alt="A &quot;B&quot; &amp; &lt;3"></p>\n\n## 다음');
    expect(mappedBody(post,[first],[{center:false,width:'100%'}])).toContain('width="100%"');
    expect(mappedBody(post,[first],[{center:true,width:'auto'}])).not.toContain('width=');
    expect(mappedBody(post,[first],[{center:true,width:'8192'}])).toContain('width="8192"');
    expect(post.body).toBe(prefix+marker+'\n## 다음');
  });
  it('rejects unsafe widths, shifted positions and oversized UTF-8 results',()=>{
    for (const width of ['101%','8193','0','-1','50vw','1" onload="x'])
      expect(()=>mappedBody(post,[first],[{center:true,width}])).toThrow(/너비/);
    expect(()=>mappedBody({...post,body:'x'+post.body},[first],[place])).toThrow(/위치/);
    expect(()=>mappedBody({...post,body:post.body+'한'.repeat(87360)},[first],[place])).toThrow(/256KiB/);
  });
  it('preserves text on either side of an inline image with a width',()=>{
    const body = 'A '+marker+' B';
    const placements = [{...place,start:2,end:2+marker.length}];
    expect(mappedBody({...post,body,placements},[first],[{center:false,width:'200'}]))
      .toMatch(/^A <img .* width="200" .*?> B$/);
  });
});
