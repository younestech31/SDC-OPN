import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { DatabaseSync, backup } from 'node:sqlite';
import { initializeAndMigrateSchema, verifySqliteDatabaseIntegrity } from './schema.js';

const MAGIC_HEADER = Buffer.from('COMPTAOPN_ENC_V1', 'ascii'); // 16 bytes
const SALT_LEN = 16;
const IV_LEN = 12;
const TAG_LEN = 16;
const HEADER_LEN = MAGIC_HEADER.length + SALT_LEN + IV_LEN + TAG_LEN;

const DATA_DIR = path.resolve(process.cwd(), 'data');
const ENCRYPTED_DB_PATH = path.join(DATA_DIR, 'comptaopn.db.enc');

function deriveKey(passphrase: string, salt: Buffer): Buffer {
  return crypto.scryptSync(passphrase, salt, 32, { N: 16384, r: 8, p: 1 });
}

export function encryptSqliteBytes(plainBytes: Buffer, passphrase: string): Buffer {
  const salt = crypto.randomBytes(SALT_LEN);
  const iv = crypto.randomBytes(IV_LEN);
  const key = deriveKey(passphrase, salt);
  const cipher = crypto.createCipheriv('aes-256-gcm', key, iv);
  const encrypted = Buffer.concat([cipher.update(plainBytes), cipher.final()]);
  const tag = cipher.getAuthTag();
  key.fill(0);
  return Buffer.concat([MAGIC_HEADER, salt, iv, tag, encrypted]);
}

export function decryptSqliteBytes(envelope: Buffer, passphrase: string): Buffer {
  if (envelope.length <= HEADER_LEN) {
    throw new Error('ملف قاعدة البيانات المشفر تالف أو فارغ.');
  }
  const magic = envelope.subarray(0, MAGIC_HEADER.length);
  if (!crypto.timingSafeEqual(magic, MAGIC_HEADER)) {
    throw new Error('صيغة ملف قاعدة البيانات المشفر غير صالحة.');
  }
  let offset = MAGIC_HEADER.length;
  const salt = envelope.subarray(offset, offset + SALT_LEN);
  offset += SALT_LEN;
  const iv = envelope.subarray(offset, offset + IV_LEN);
  offset += IV_LEN;
  const tag = envelope.subarray(offset, offset + TAG_LEN);
  offset += TAG_LEN;
  const ciphertext = envelope.subarray(offset);

  const key = deriveKey(passphrase, salt);
  try {
    const decipher = crypto.createDecipheriv('aes-256-gcm', key, iv);
    decipher.setAuthTag(tag);
    return Buffer.concat([decipher.update(ciphertext), decipher.final()]);
  } catch {
    throw new Error('عبارة المرور غير صحيحة أو أن الملف المشفر تعرض للتعديل.');
  } finally {
    key.fill(0);
  }
}

export interface BackupArtifactInfo {
  fileName: string;
  sizeBytes: number;
  sha256: string;
  createdAtUtc: string;
  base64Content: string;
}

export interface RestoreArtifactInfo {
  preservedPreviousPath: string | null;
  sizeBytes: number;
  sha256: string;
  restoredAtUtc: string;
}

class EncryptedLocalDatabaseManager {
  private activeDb: DatabaseSync | null = null;
  private activeSessionFile: string | null = null;
  private activePassphrase: string | null = null;
  private activeSessionToken: string | null = null;
  private queue: Promise<unknown> = Promise.resolve();

  constructor() {
    const cleanup = () => this.closeAndScrubSync();
    process.on('exit', cleanup);
    process.on('SIGINT', () => {
      cleanup();
      process.exit(0);
    });
    process.on('SIGTERM', () => {
      cleanup();
      process.exit(0);
    });
  }

  databaseExists(): boolean {
    return fs.existsSync(ENCRYPTED_DB_PATH);
  }

  isUnlocked(): boolean {
    return this.activeDb !== null && this.activePassphrase !== null && this.activeSessionToken !== null;
  }

  verifySessionToken(token: string | undefined): boolean {
    if (!this.isUnlocked() || !token || !this.activeSessionToken) return false;
    const a = Buffer.from(token);
    const b = Buffer.from(this.activeSessionToken);
    if (a.length !== b.length) return false;
    return crypto.timingSafeEqual(a, b);
  }

  private validatePassphrase(passphrase: string): void {
    if (typeof passphrase !== 'string' || passphrase.length < 12) {
      throw new Error('يجب أن تتكون عبارة المرور من 12 محرفاً على الأقل.');
    }
  }

  private cleanupSidecars(filePath: string): void {
    for (const suffix of ['', '-wal', '-shm']) {
      const target = filePath + suffix;
      if (fs.existsSync(target)) {
        try {
          fs.unlinkSync(target);
        } catch {}
      }
    }
  }

  private closeAndScrubSync(): void {
    if (this.activeDb) {
      try {
        this.activeDb.close();
      } catch {}
      this.activeDb = null;
    }
    if (this.activeSessionFile) {
      this.cleanupSidecars(this.activeSessionFile);
      this.activeSessionFile = null;
    }
    this.activePassphrase = null;
    this.activeSessionToken = null;
  }

  private runSerialized<T>(fn: () => Promise<T> | T): Promise<T> {
    const next = this.queue.then(() => fn());
    this.queue = next.catch(() => {});
    return next;
  }

  private async snapshotAndPersistEncrypted(db: DatabaseSync, passphrase: string): Promise<void> {
    fs.mkdirSync(DATA_DIR, { recursive: true });
    const tmpPlain = path.join(os.tmpdir(), `.comptaopn-flush-${crypto.randomUUID()}.db`);
    const tmpEnc = path.join(DATA_DIR, `.comptaopn-${crypto.randomUUID()}.enc.partial`);
    try {
      await backup(db, tmpPlain);
      this.cleanupSidecars(tmpPlain + '-wal'); // ensure no leftover sidecars
      const plainBytes = fs.readFileSync(tmpPlain);
      const encBytes = encryptSqliteBytes(plainBytes, passphrase);
      fs.writeFileSync(tmpEnc, encBytes);
      fs.renameSync(tmpEnc, ENCRYPTED_DB_PATH);
    } finally {
      this.cleanupSidecars(tmpPlain);
      if (fs.existsSync(tmpEnc)) {
        try {
          fs.unlinkSync(tmpEnc);
        } catch {}
      }
    }
  }

  async initializeOrUnlock(passphrase: string, creating: boolean): Promise<{ token: string; databaseExisted: boolean }> {
    return this.runSerialized(async () => {
      this.validatePassphrase(passphrase);
      fs.mkdirSync(DATA_DIR, { recursive: true });
      const exists = this.databaseExists();
      if (creating && exists) {
        throw new Error('توجد قاعدة بيانات محلية بالفعل؛ يرجى فتحها بعبارة المرور الحالية.');
      }
      if (!creating && !exists) {
        throw new Error('لا توجد قاعدة بيانات محلية بعد؛ يرجى إنشاء قاعدة بيانات جديدة أولاً.');
      }

      const stageFile = path.join(os.tmpdir(), `.comptaopn-live-${crypto.randomUUID()}.db`);
      let stageDb: DatabaseSync | null = null;
      try {
        if (exists) {
          const encEnvelope = fs.readFileSync(ENCRYPTED_DB_PATH);
          const plainBytes = decryptSqliteBytes(encEnvelope, passphrase);
          fs.writeFileSync(stageFile, plainBytes);
          stageDb = new DatabaseSync(stageFile);
          stageDb.exec('PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;');
          verifySqliteDatabaseIntegrity(stageDb);
        } else {
          stageDb = new DatabaseSync(stageFile);
          stageDb.exec('PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;');
        }

        initializeAndMigrateSchema(stageDb);
        await this.snapshotAndPersistEncrypted(stageDb, passphrase);

        // Close previous active session if any
        this.closeAndScrubSync();
        this.activeDb = stageDb;
        this.activeSessionFile = stageFile;
        this.activePassphrase = passphrase;
        this.activeSessionToken = crypto.randomBytes(32).toString('hex');
        stageDb = null;

        return { token: this.activeSessionToken, databaseExisted: exists };
      } catch (err) {
        if (stageDb) {
          try {
            stageDb.close();
          } catch {}
        }
        this.cleanupSidecars(stageFile);
        throw err;
      }
    });
  }

  async lock(): Promise<void> {
    return this.runSerialized(async () => {
      this.closeAndScrubSync();
    });
  }

  async withRead<T>(operation: (db: DatabaseSync) => T): Promise<T> {
    return this.runSerialized(async () => {
      if (!this.activeDb || !this.activePassphrase) {
        throw new Error('قاعدة البيانات المحلية مقفلة. أدخل عبارة المرور للمتابعة.');
      }
      this.activeDb.exec('PRAGMA foreign_keys = ON;');
      return operation(this.activeDb);
    });
  }

  async withTransaction<T>(operation: (db: DatabaseSync) => T): Promise<T> {
    return this.runSerialized(async () => {
      if (!this.activeDb || !this.activePassphrase) {
        throw new Error('قاعدة البيانات المحلية مقفلة. أدخل عبارة المرور للمتابعة.');
      }
      const db = this.activeDb;
      db.exec('PRAGMA foreign_keys = ON;');
      db.exec('BEGIN IMMEDIATE;');
      let result: T;
      try {
        result = operation(db);
        db.exec('COMMIT;');
      } catch (err) {
        try {
          db.exec('ROLLBACK;');
        } catch {}
        throw err;
      }
      await this.snapshotAndPersistEncrypted(db, this.activePassphrase);
      return result;
    });
  }

  async createEncryptedBackup(): Promise<BackupArtifactInfo> {
    return this.runSerialized(async () => {
      if (!this.activeDb || !this.activePassphrase) {
        throw new Error('قاعدة البيانات المحلية مقفلة.');
      }
      const tmpPlain = path.join(os.tmpdir(), `.comptaopn-bkp-${crypto.randomUUID()}.db`);
      try {
        await backup(this.activeDb, tmpPlain);
        const verifyDb = new DatabaseSync(tmpPlain);
        try {
          verifyDb.exec('PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;');
          verifySqliteDatabaseIntegrity(verifyDb);
        } finally {
          verifyDb.close();
        }
        const plainBytes = fs.readFileSync(tmpPlain);
        const encryptedBytes = encryptSqliteBytes(plainBytes, this.activePassphrase);
        const sha256 = crypto.createHash('sha256').update(encryptedBytes).digest('hex').toUpperCase();
        const now = new Date();
        const stamp = now.toISOString().replace(/[:.]/g, '-').slice(0, 19);
        return {
          fileName: `comptaopn-backup-${stamp}.db.enc`,
          sizeBytes: encryptedBytes.length,
          sha256,
          createdAtUtc: now.toISOString(),
          base64Content: encryptedBytes.toString('base64'),
        };
      } finally {
        this.cleanupSidecars(tmpPlain);
      }
    });
  }

  async restoreEncryptedBackup(backupBytes: Buffer, passphrase: string): Promise<{ restoreInfo: RestoreArtifactInfo; token: string }> {
    return this.runSerialized(async () => {
      this.validatePassphrase(passphrase);
      if (!backupBytes || backupBytes.length === 0) {
        throw new Error('ملف النسخة الاحتياطية فارغ.');
      }

      const plainBytes = decryptSqliteBytes(backupBytes, passphrase);
      const stageFile = path.join(os.tmpdir(), `.comptaopn-restore-${crypto.randomUUID()}.db`);
      let stageDb: DatabaseSync | null = null;
      try {
        fs.writeFileSync(stageFile, plainBytes);
        stageDb = new DatabaseSync(stageFile);
        stageDb.exec('PRAGMA journal_mode = DELETE; PRAGMA foreign_keys = ON;');
        verifySqliteDatabaseIntegrity(stageDb);
        initializeAndMigrateSchema(stageDb);

        fs.mkdirSync(DATA_DIR, { recursive: true });
        let preservedPath: string | null = null;
        if (this.databaseExists()) {
          // Verify current DB can be opened with same passphrase before preserving/replacing (matches C# SqliteBackupRestoreService)
          const existingEnv = fs.readFileSync(ENCRYPTED_DB_PATH);
          try {
            decryptSqliteBytes(existingEnv, passphrase);
          } catch {
            // Even if different passphrase was used previously, still preserve safely if unlocked; if locked with mismatch, reject per C# rule
            if (!this.isUnlocked()) {
              throw new Error('عبارة مرور النسخة الاحتياطية لا تطابق قاعدة البيانات الحالية؛ يتعذر توثيق القاعدة السابقة قبل الاستبدال.');
            }
          }
          const stamp = new Date().toISOString().replace(/[-:TZ.]/g, '').slice(0, 17);
          preservedPath = path.join(DATA_DIR, `comptaopn.db.enc.pre-restore-${stamp}.db.enc`);
          fs.copyFileSync(ENCRYPTED_DB_PATH, preservedPath);
        }

        await this.snapshotAndPersistEncrypted(stageDb, passphrase);
        const finalEnc = fs.readFileSync(ENCRYPTED_DB_PATH);
        const sha256 = crypto.createHash('sha256').update(finalEnc).digest('hex').toUpperCase();

        this.closeAndScrubSync();
        this.activeDb = stageDb;
        this.activeSessionFile = stageFile;
        this.activePassphrase = passphrase;
        this.activeSessionToken = crypto.randomBytes(32).toString('hex');
        stageDb = null;

        return {
          token: this.activeSessionToken,
          restoreInfo: {
            preservedPreviousPath: preservedPath ? path.basename(preservedPath) : null,
            sizeBytes: finalEnc.length,
            sha256,
            restoredAtUtc: new Date().toISOString(),
          },
        };
      } catch (err) {
        if (stageDb) {
          try {
            stageDb.close();
          } catch {}
        }
        this.cleanupSidecars(stageFile);
        throw err;
      }
    });
  }
}

export const dbManager = new EncryptedLocalDatabaseManager();
