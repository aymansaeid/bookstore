/** A piece of Efendi's reply: plain text, or a book title that was inside «». */
export interface ReplyPart {
  text: string;
  title: boolean;
}

/**
 * Splits a reply into text and «titles» so React can bold the titles. The
 * reply is plain text: nothing in it is ever treated as HTML or Markdown.
 */
export function splitReply(reply: string): ReplyPart[] {
  const parts: ReplyPart[] = [];
  const pattern = /«[^«»\n]{1,200}»/g;
  let last = 0;
  for (const match of reply.matchAll(pattern)) {
    if (match.index > last) parts.push({ text: reply.slice(last, match.index), title: false });
    parts.push({ text: match[0], title: true });
    last = match.index + match[0].length;
  }
  if (last < reply.length) parts.push({ text: reply.slice(last), title: false });
  return parts;
}
