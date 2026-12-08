// frontend/src/pages/DocumentPage/participants.ts
//
// Участники документа: роли, типы сторон и правила заполнения.
// Правила формата повторяют домен: СНИЛС 11 цифр (на экране — «123-456-789 01»),
// НРС НОПРИЗ — П-123456, ПИ-123456, И-123456 или полный номер
// П-123-123456789012-2026. Пустое поле означает «не требуется».

import type { ParticipantKind, PartyTypeCode } from '@/api';

/** Какие поля обязательны для типа стороны: ФЛ — СНИЛС, ИП — СНИЛС и НРС, ЮЛ — НРС. */
export const PARTY_TYPE_REQUIREMENTS: Record<
  PartyTypeCode,
  { snils: boolean; nrs: boolean }
> = {
  Individual: { snils: true, nrs: false },
  Entrepreneur: { snils: true, nrs: true },
  Organization: { snils: false, nrs: true },
  Foreign: { snils: false, nrs: false },
};

/** Подсказка под полем «Тип стороны». */
export const PARTY_TYPE_HINTS: Record<PartyTypeCode, string> = {
  Individual: 'Физическое лицо: обязателен СНИЛС.',
  Entrepreneur: 'Индивидуальный предприниматель: обязательны СНИЛС и номер НРС.',
  Organization: 'Юридическое лицо: обязателен номер НРС НОПРИЗ.',
  Foreign: 'Иностранная организация: СНИЛС и НРС не требуются.',
};

export const PARTICIPANT_KINDS: ParticipantKind[] = [
  'Customer',
  'Designer',
  'Gip',
  'Gap',
  'Nrs',
  'Surveyor',
  'Contractor',
];

export const PARTY_TYPES: PartyTypeCode[] = ['Organization', 'Entrepreneur', 'Individual', 'Foreign'];

const SNILS_DISPLAY = /^\d{3}-\d{3}-\d{3} \d{2}$/;
const SNILS_DIGITS = /^\d{11}$/;
const NRS_SHORT = /^(П|ПИ|И)-\d{6}$/;
const NRS_FULL = /^(П|ПИ|И)-\d{3}-\d{12}-\d{4}$/;

/** Маска СНИЛС по мере ввода: 12345678901 → «123-456-789 01». */
export function formatSnils(value: string): string {
  const digits = value.replace(/\D/g, '').slice(0, 11);

  if (digits.length <= 3) return digits;
  if (digits.length <= 6) return `${digits.slice(0, 3)}-${digits.slice(3)}`;
  if (digits.length <= 9) return `${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6)}`;
  return `${digits.slice(0, 3)}-${digits.slice(3, 6)}-${digits.slice(6, 9)} ${digits.slice(9)}`;
}

/** СНИЛС в том виде, в каком его ждёт сервер: 11 цифр. */
export function snilsForServer(value: string): string | null {
  const digits = value.replace(/\D/g, '');
  return digits ? digits : null;
}

/** Проверка СНИЛС: на экране «123-456-789 01», в запросе 11 цифр. */
export function validateSnils(value: string): string | undefined {
  const trimmed = value.trim();
  if (!trimmed) return undefined;

  const digits = trimmed.replace(/\D/g, '');

  if (!SNILS_DIGITS.test(digits) || (!SNILS_DISPLAY.test(trimmed) && trimmed !== digits)) {
    return 'СНИЛС — 11 цифр в формате 123-456-789 01.';
  }

  return undefined;
}

/** Проверка номера НРС НОПРИЗ. */
export function validateNrs(value: string): string | undefined {
  const trimmed = value.trim();
  if (!trimmed) return undefined;

  if (!NRS_SHORT.test(trimmed) && !NRS_FULL.test(trimmed)) {
    return 'НРС — П-123456, ПИ-123456, И-123456 или П-123-123456789012-2026.';
  }

  return undefined;
}

/** Обязательные поля по типу стороны — до отправки, чтобы не ловить 400. */
export function requiredFieldErrors(params: {
  partyType: PartyTypeCode;
  snils: string;
  nrs: string;
}): Record<string, string> {
  const requirements = PARTY_TYPE_REQUIREMENTS[params.partyType];
  const errors: Record<string, string> = {};

  if (requirements.snils && !params.snils.trim()) {
    errors.snils = 'Для этого типа стороны СНИЛС обязателен.';
  }

  if (requirements.nrs && !params.nrs.trim()) {
    errors.nrs = 'Для этого типа стороны номер НРС обязателен.';
  }

  return errors;
}
