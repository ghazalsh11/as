import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import JSZip from 'jszip';

const ROOT_DIR = process.cwd();
const BACKEND_DIR = path.resolve(ROOT_DIR, 'ABRESAN.Backend');
const PUBLIC_DIR = path.resolve(ROOT_DIR, 'public');
const OUTPUT_ZIP = path.resolve(PUBLIC_DIR, 'ABRESAN.Backend.zip');

const EXCLUDED_DIRS = new Set(['bin', 'obj', '.git', 'node_modules', 'TestResults', 'publish']);

function collectFiles(dirPath, baseDir) {
  const results = [];
  const entries = fs.readdirSync(dirPath, { withFileTypes: true });
  for (const entry of entries) {
    if (entry.isDirectory()) {
      if (EXCLUDED_DIRS.has(entry.name)) continue;
      results.push(...collectFiles(path.join(dirPath, entry.name), baseDir));
    } else if (entry.isFile()) {
      const fullPath = path.join(dirPath, entry.name);
      const relativePath = path.relative(baseDir, fullPath).split(path.sep).join('/');
      results.push({ fullPath, relativePath });
    }
  }
  return results;
}

async function main() {
  if (!fs.existsSync(BACKEND_DIR)) {
    throw new Error(`Backend directory not found: ${BACKEND_DIR}`);
  }

  const dockerfileDiskPath = path.join(BACKEND_DIR, 'Dockerfile');
  if (!fs.existsSync(dockerfileDiskPath)) {
    throw new Error(`Required Dockerfile missing on disk: ${dockerfileDiskPath}`);
  }

  const files = collectFiles(BACKEND_DIR, BACKEND_DIR).sort((a, b) =>
    a.relativePath.localeCompare(b.relativePath)
  );

  const zip = new JSZip();
  for (const file of files) {
    const content = fs.readFileSync(file.fullPath);
    zip.file(`ABRESAN.Backend/${file.relativePath}`, content);
  }

  fs.mkdirSync(PUBLIC_DIR, { recursive: true });
  const zipBuffer = await zip.generateAsync({
    type: 'nodebuffer',
    compression: 'DEFLATE',
    compressionOptions: { level: 6 },
  });
  fs.writeFileSync(OUTPUT_ZIP, zipBuffer);

  // Re-open the actual written ZIP archive and verify ABRESAN.Backend/Dockerfile is present and exact.
  const writtenBuffer = fs.readFileSync(OUTPUT_ZIP);
  const verifiedZip = await JSZip.loadAsync(writtenBuffer);
  const entries = Object.keys(verifiedZip.files)
    .filter((name) => !verifiedZip.files[name].dir)
    .sort();

  const expectedEntry = 'ABRESAN.Backend/Dockerfile';
  const expectedContainerfileEntry = 'ABRESAN.Backend/docker/abresan-api.containerfile';
  const dockerEntry = verifiedZip.file(expectedEntry);
  const containerfileEntry = verifiedZip.file(expectedContainerfileEntry);
  if (!dockerEntry) {
    throw new Error(`VERIFICATION FAILED: "${expectedEntry}" is NOT present inside ${OUTPUT_ZIP}`);
  }
  if (!containerfileEntry) {
    throw new Error(`VERIFICATION FAILED: "${expectedContainerfileEntry}" is NOT present inside ${OUTPUT_ZIP}`);
  }

  const archivedDockerfileText = await dockerEntry.async('string');
  const archivedContainerfileText = await containerfileEntry.async('string');
  const diskDockerfileText = fs.readFileSync(dockerfileDiskPath, 'utf8');
  if (archivedDockerfileText !== diskDockerfileText) {
    throw new Error(`VERIFICATION FAILED: "${expectedEntry}" content inside ZIP does not match disk file.`);
  }
  if (archivedContainerfileText !== diskDockerfileText) {
    throw new Error(`VERIFICATION FAILED: "${expectedContainerfileEntry}" content does not match Dockerfile.`);
  }

  const composeEntry = verifiedZip.file('ABRESAN.Backend/docker-compose.yml');
  if (!composeEntry) {
    throw new Error(`VERIFICATION FAILED: "ABRESAN.Backend/docker-compose.yml" is missing inside ${OUTPUT_ZIP}`);
  }
  const composeText = await composeEntry.async('string');
  if (!composeText.includes('dockerfile: docker/abresan-api.containerfile')) {
    throw new Error('VERIFICATION FAILED: docker-compose.yml does not reference docker/abresan-api.containerfile');
  }

  const sha256 = crypto.createHash('sha256').update(archivedDockerfileText, 'utf8').digest('hex');

  console.log(`ZIP_VERIFIED: ${OUTPUT_ZIP}`);
  console.log(`TOTAL_FILES_IN_ZIP: ${entries.length}`);
  console.log(`ZIP_SIZE_BYTES: ${writtenBuffer.length}`);
  console.log(`DOCKERFILE_ARCHIVE_PATH: ${expectedEntry}`);
  console.log(`CONTAINERFILE_ARCHIVE_PATH: ${expectedContainerfileEntry}`);
  console.log(`DOCKERFILE_BYTES: ${Buffer.byteLength(archivedDockerfileText, 'utf8')}`);
  console.log(`DOCKERFILE_SHA256: ${sha256}`);
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
