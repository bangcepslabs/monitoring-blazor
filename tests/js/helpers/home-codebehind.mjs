import { readFile, readdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const pagesDirectory = fileURLToPath(new URL('../../../Components/Pages/', import.meta.url));

export async function readHomeCodeBehind() {
  const files = (await readdir(pagesDirectory))
    .filter((name) => name.startsWith('Home.') && name.endsWith('.cs'))
    .sort();

  return (await Promise.all(files.map((name) => readFile(join(pagesDirectory, name), 'utf8')))).join('\n');
}
