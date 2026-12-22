import { expect, test } from 'vitest';
import { htmlPicture, htmlPictures, savedLayout } from '../src/lib/noteImageLayout';

const src = 'https://velog.velcdn.com/images/test/fig.png';
const tag = '<IMG width="500" src="'+src+'" alt="그림" />';
test('reads only standalone pictures and preserves per-occurrence layout',()=>{
  const wrapped="<p align='center'>\n"+tag+"\n</p>";
  expect(htmlPicture(wrapped)).toEqual({src,alt:'그림',center:true,width:'500px'});
  expect(htmlPictures(wrapped+'\n'+tag)?.map(x=>x.center)).toEqual([true,false]);
  expect(htmlPicture(tag.replace('500','75%'))?.width).toBe('75%');
  expect(savedLayout('jasbyte-image-v1 center 500px')).toEqual({center:true,width:'500px'});
  expect(savedLayout('jasbyte-image-v1 center 101%')).toBeUndefined();
});
test('rejects ambiguous markup and arbitrary CSS',()=>{
  for(const attr of ['width="1"','onerror="anything"','style="x"','srcset="x"'])
    expect(htmlPicture(tag.replace('/>',attr+'>'))).toBeUndefined();
  for(const w of ['0','8193','101%','1em','calc(1px)'])
    expect(htmlPicture(tag.replace('500',w))).toBeUndefined();
  expect(htmlPictures('<script>'+tag+'</script>')).toBeUndefined();
  expect(htmlPictures(tag+'oops')).toBeUndefined();
});
