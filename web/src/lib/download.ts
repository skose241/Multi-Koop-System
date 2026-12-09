/** Bellekteki dosyayı tarayıcıya indirtir. */
export function saveBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  link.remove();
  // Tarayıcı indirmeyi başlatana kadar adres geçerli kalmalı (yavaş makinelerde anında iptal indirmeyi bozar).
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
