import { createHighlighterCore } from '@shikijs/core';
import { createJavaScriptRegexEngine } from '@shikijs/engine-javascript';
import csharp from '@shikijs/langs/csharp';
import dark from '@shikijs/themes/github-dark';

const highlighter = createHighlighterCore({
  engine:createJavaScriptRegexEngine(), langs:[csharp], themes:[dark],
});

export async function highlight(code: HTMLElement, source: string) {
  const lines = (await highlighter).codeToTokensBase(source, { lang:'csharp', theme:'github-dark' });
  const fragment = document.createDocumentFragment();
  for (const [index, line] of lines.entries()) {
    if (index) fragment.append('\n');
    for (const token of line) {
      if (!token.color || !/^#[0-9a-f]{6}$/i.test(token.color)) {
        fragment.append(token.content);
        continue;
      }
      const span = document.createElement('span');
      span.style.color = token.color;
      span.textContent = token.content;
      fragment.append(span);
    }
  }
  if (fragment.textContent === source) code.replaceChildren(fragment);
}
