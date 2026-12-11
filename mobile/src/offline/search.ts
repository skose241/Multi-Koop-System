const FOLD: Record<string, string> = {
  İ: 'i',
  I: 'i',
  ı: 'i',
  Ş: 's',
  ş: 's',
  Ğ: 'g',
  ğ: 'g',
  Ü: 'u',
  ü: 'u',
  Ö: 'o',
  ö: 'o',
  Ç: 'c',
  ç: 'c',
  Â: 'a',
  â: 'a',
  Î: 'i',
  î: 'i',
  Û: 'u',
  û: 'u',
};

/** Türkçe harf duyarsız arama için: İ/I/ı/i ve ş/s, ğ/g, ü/u, ö/o, ç/c aynı sayılır. */
export function foldTr(text: string): string {
  let out = '';
  for (const ch of text) out += FOLD[ch] ?? ch;
  return out.toLowerCase().replace(/\s+/g, ' ').trim();
}

/** Her sözcük üye no ya da adda geçmelidir. Boş arama her şeyle eşleşir. */
export function matchesQuery(memberNo: string, name: string, query: string): boolean {
  const q = foldTr(query);
  if (!q) return true;
  const hay = `${foldTr(memberNo)} ${foldTr(name)}`;
  return q.split(' ').every((token) => hay.includes(token));
}
