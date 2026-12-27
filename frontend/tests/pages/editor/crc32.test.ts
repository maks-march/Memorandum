// @vitest-environment node
import { describe, expect, it } from 'vitest';
import { computeFileCrc32 } from '@/pages/DocumentEditorPage/crc32';

function makeFile(content: string, name = 'test.bin'): File {
  const bytes = new TextEncoder().encode(content);
  const file = new File([bytes], name, { type: 'application/octet-stream' });
  // Полифилл File.prototype.arrayBuffer для jsdom при необходимости
  if (typeof file.arrayBuffer !== 'function') {
    Object.defineProperty(file, 'arrayBuffer', {
      value: () => Promise.resolve(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength)),
    });
  }
  return file;
}

describe('computeFileCrc32 (CRC32-IEEE 802.3)', () => {
  it('соответствует эталонному вектору "123456789" -> CBF43926', async () => {
    const hash = await computeFileCrc32(makeFile('123456789'));
    expect(hash).toBe('CBF43926');
  });

  it('возвращает 00000000 для пустого файла', async () => {
    const hash = await computeFileCrc32(makeFile(''));
    expect(hash).toBe('00000000');
  });

  it('возвращает 8-символьный hex верхнего регистра для кириллицы', async () => {
    const hash = await computeFileCrc32(makeFile('Пояснительная записка ПЗ-01.07'));
    expect(hash).toMatch(/^[0-9A-F]{8}$/);
  });
});
