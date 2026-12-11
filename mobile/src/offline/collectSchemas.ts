import { z } from 'zod';
import { kgLabel, parseKgInput, toGrams } from './kg';

/** Miktar alanı: virgül/nokta kabul, en çok 3 ondalık, sıfırdan büyük, sunucunun üst sınırını aşmayan. */
export const kgFieldSchema = (maxKg: string) =>
  z.string().superRefine((value, ctx) => {
    const parsed = parseKgInput(value);
    const fail = (message: string) => ctx.addIssue({ code: 'custom', message });
    if (!parsed.ok) {
      if (parsed.reason === 'empty') return fail('Miktarı yazın.');
      if (parsed.reason === 'decimals') return fail('En çok 3 ondalık yazabilirsiniz. Örnek: 12,5');
      if (parsed.reason === 'zero') return fail('Miktar sıfırdan büyük olmalı.');
      return fail('Yalnızca rakam yazın. Örnek: 12,5');
    }
    if (parsed.grams > toGrams(maxKg)) fail(`En çok ${kgLabel(maxKg)} yazabilirsiniz.`);
  });

export const entryFormSchema = (maxKg: string) => z.object({ kg: kgFieldSchema(maxKg) });
export type EntryFormValues = { kg: string };

export const correctFormSchema = (maxKg: string) =>
  z.object({
    kg: kgFieldSchema(maxKg),
    reason: z
      .string()
      .trim()
      .min(3, 'Gerekçe en az 3 harf olmalı.')
      .max(300, 'Gerekçe en çok 300 harf olabilir.'),
  });
export type CorrectFormValues = { kg: string; reason: string };

export const REASON_CHOICES = ['Yanlış okundu', 'Yanlış yazıldı'] as const;
