'use strict';

// PhotoRec headless runner (TestDisk & PhotoRec, GPL-2.0 - https://www.cgsecurity.org/).
// Runs photorec_win.exe in scripted mode, watches the recup_dir.* output folder and
// streams newly recovered files as they appear. Never deletes anything.

const fs = require('fs');
const path = require('path');
const { spawn, execFile } = require('child_process');

const PHOTOREC_EXE = path.join(__dirname, 'testdisk', 'photorec_win.exe');

// Only format keys accepted by PhotoRec 7.2 `fileopt` (verified against the binary).
const FORMAT_GROUPS = {
    all: { label: 'Tất cả định dạng', formats: null },
    photo: {
        label: 'Ảnh',
        formats: ['jpg', 'png', 'gif', 'bmp', 'tif', 'psd', 'ico', 'bpg', 'raf', 'orf', 'rw2', 'mrw', 'x3f', 'exr', 'pcx', 'wmf', 'emf', 'xcf']
    },
    video: {
        label: 'Video & âm thanh',
        formats: ['mov', 'mkv', 'mpg', 'flv', 'riff', 'm2ts', 'ts', 'asf', 'rm', 'swf', 'mp3', 'ogg', 'flac', 'mid', 'amr', 'aif', 'au', 'ra']
    },
    docs: {
        label: 'Tài liệu',
        formats: ['doc', 'pdf', 'txt', 'xml', 'zip', 'rar', '7z', 'gz', 'tar', 'sqlite', 'db', 'pst', 'mdb', 'accdb', 'dbf', 'chm']
    },
    media: {
        label: 'Ảnh & video',
        formats: ['jpg', 'png', 'gif', 'bmp', 'tif', 'psd', 'ico', 'bpg', 'raf', 'orf', 'rw2', 'mrw', 'x3f', 'exr', 'pcx', 'wmf', 'emf', 'xcf',
            'mov', 'mkv', 'mpg', 'flv', 'riff', 'm2ts', 'ts', 'asf', 'rm', 'swf', 'mp3', 'ogg', 'flac', 'mid', 'amr', 'aif', 'au', 'ra']
    }
};

const ALLOWED_FORMATS = new Set(Array.from(new Set(Object.values(FORMAT_GROUPS)
    .filter(g => Array.isArray(g.formats))
    .flatMap(g => g.formats))));

function formatBytes(b) {
    b = Number(b) || 0;
    if (b >= 1073741824) return (b / 1073741824).toFixed(2) + ' GB';
    if (b >= 1048576) return (b / 1048576).toFixed(2) + ' MB';
    if (b >= 1024) return (b / 1024).toFixed(1) + ' KB';
    return b + ' B';
}

function formatDate(d) {
    const p = (n) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
}

function buildFileOpt(formatGroup, customFormats) {
    let formats = null;
    if (Array.isArray(customFormats) && customFormats.length > 0) {
        formats = customFormats.map(f => String(f).trim().toLowerCase()).filter(f => ALLOWED_FORMATS.has(f));
    } else if (formatGroup && formatGroup !== 'all' && FORMAT_GROUPS[formatGroup] && FORMAT_GROUPS[formatGroup].formats) {
        formats = FORMAT_GROUPS[formatGroup].formats;
    }
    if (!formats || formats.length === 0) return 'fileopt,everything,enable';
    return 'fileopt,everything,disable,' + Array.from(new Set(formats)).map(f => `${f},enable`).join(',');
}

function buildCommand(formatGroup, customFormats, wholeSpace) {
    return `partition_none,${buildFileOpt(formatGroup, customFormats)},${wholeSpace ? 'wholespace' : 'freespace'},search`;
}

async function collectFilesRecursive(dir, out, depth = 0) {
    if (depth > 4) return;
    let entries;
    try { entries = await fs.promises.readdir(dir, { withFileTypes: true }); } catch (e) { return; }
    for (const entry of entries) {
        if (entry.isSymbolicLink()) continue;
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) await collectFilesRecursive(full, out, depth + 1);
        else if (entry.isFile()) out.push(full);
    }
}

let activeJob = null;

function killProcessTree(pid) {
    return new Promise((resolve) => {
        if (!pid) return resolve();
        try {
            execFile('taskkill', ['/PID', String(pid), '/T', '/F'], { windowsHide: true, timeout: 8000 }, () => resolve());
        } catch (e) {
            resolve();
        }
    });
}

/**
 * Start a PhotoRec job.
 * @param {object} opts
 *   device         raw device to scan, e.g. "\\\\.\\C:" or a disk image path
 *   baseDir        parent directory for the output folder (must exist or be creatable)
 *   baseName       base name of the output folder (PhotoRec appends ".1", ".2"...)
 *   workDir        directory used as cwd for photorec.log (unique per run recommended)
 *   formatGroup    'all' | 'photo' | 'video' | 'docs' | 'media'
 *   formats        optional explicit list of PhotoRec format keys
 *   wholeSpace     boolean (true => wholespace, false/undefined => freespace)
 *   timeoutMs      optional safety timeout (default 3h)
 *   emitItem(item, stat) called for every recovered file
 *   emitProgress(info) called periodically
 */
function startPhotoRecJob(opts) {
    return new Promise((resolve) => {
        if (activeJob) {
            resolve({ success: false, busy: true, count: 0, error: 'Đang có một phiên quét PhotoRec khác chạy.' });
            return;
        }
        if (!fs.existsSync(PHOTOREC_EXE)) {
            resolve({ success: false, count: 0, error: 'Không tìm thấy photorec_win.exe trong thư mục testdisk.' });
            return;
        }
        const device = String(opts.device || '').trim();
        if (!device) {
            resolve({ success: false, count: 0, error: 'Chưa chọn ổ đĩa cần quét.' });
            return;
        }
        const baseDir = opts.baseDir;
        const baseNameRaw = String(opts.baseName || ('PMshield_PhotoRec_' + Date.now())).trim();
        let baseName = baseNameRaw.replace(/[\\/:*?"<>|]+/g, '_');
        const workDir = opts.workDir || baseDir;
        const emitItem = typeof opts.emitItem === 'function' ? opts.emitItem : () => {};
        const emitProgress = typeof opts.emitProgress === 'function' ? opts.emitProgress : () => {};
        const timeoutMs = Number(opts.timeoutMs) > 0 ? Number(opts.timeoutMs) : 3 * 60 * 60 * 1000;

        try {
            fs.mkdirSync(baseDir, { recursive: true });
            fs.mkdirSync(workDir, { recursive: true });
        } catch (e) {
            resolve({ success: false, count: 0, error: 'Không tạo được thư mục kết quả: ' + e.message });
            return;
        }

        // Ensure the base folder name is unique (PhotoRec will append .1, .2...)
        let basePath = path.join(baseDir, baseName);
        let suffix = 1;
        while (fs.existsSync(basePath + '.1') || fs.existsSync(basePath + '.2')) {
            suffix++;
            baseName = baseNameRaw.replace(/[\\/:*?"<>|]+/g, '_') + '_' + suffix;
            basePath = path.join(baseDir, baseName);
        }
        const dirPrefix = baseName + '.';
        const existingDirs = new Set();
        try {
            for (const d of fs.readdirSync(baseDir, { withFileTypes: true })) {
                if (d.isDirectory() && d.name.startsWith(dirPrefix)) existingDirs.add(d.name);
            }
        } catch (e) {}

        const cmd = buildCommand(opts.formatGroup, opts.formats, !!opts.wholeSpace);
        const args = ['/log', '/d', basePath, '/cmd', device, cmd];
        let stopReason = null; // 'user' | 'timeout' | 'shutdown'
        let settled = false;
        let child = null;
        let pollTimer = null;
        let killTimer = null;
        let polling = null;
        let finalizing = false;
        let emitted = 0;
        let emittedBytes = 0;
        let outputDir = '';
        let stdout = '';
        let stderr = '';
        const seenFiles = new Set();
        const pending = new Map();

        const finish = (result) => {
            if (settled) return;
            settled = true;
            if (pollTimer) { clearInterval(pollTimer); pollTimer = null; }
            if (killTimer) { clearTimeout(killTimer); killTimer = null; }
            if (activeJob && activeJob.finish === finish) activeJob = null;
            resolve(result);
        };

        async function listRecupFiles() {
            const files = [];
            let entries;
            try { entries = await fs.promises.readdir(baseDir, { withFileTypes: true }); } catch (e) { return files; }
            for (const d of entries) {
                if (!d.isDirectory()) continue;
                if (!d.name.startsWith(dirPrefix)) continue;
                if (existingDirs.has(d.name)) continue;
                const full = path.join(baseDir, d.name);
                if (!outputDir) outputDir = full;
                await collectFilesRecursive(full, files);
            }
            return files;
        }

        function emitFile(fp, stat) {
            const ext = (path.extname(fp).replace('.', '') || 'FILE').toUpperCase();
            const item = {
                Name: path.basename(fp),
                PhysicalPath: fp,
                OriginalFolder: '',
                DateModified: formatDate(stat.mtime),
                Size: stat.size,
                FormattedSize: formatBytes(stat.size),
                Type: ext,
                Source: 'PHOTOREC',
                ScanLayer: 'PhotoRec (khôi phục theo chữ ký tệp)'
            };
            emitted++;
            emittedBytes += stat.size;
            try { emitItem(item, stat); } catch (e) {}
        }

        async function poll(flushAll) {
            const files = await listRecupFiles();
            const present = new Set(files.map(f => f.toLowerCase()));
            for (const fp of files) {
                if (seenFiles.has(fp)) continue;
                const lowerBase = path.basename(fp).toLowerCase();
                if (lowerBase === 'report.xml' || lowerBase.startsWith('.')) continue;
                let st;
                try { st = await fs.promises.stat(fp); } catch (e) { continue; }
                if (!st.isFile() || st.size <= 0) continue;
                const prev = pending.get(fp);
                if (flushAll) {
                    pending.delete(fp);
                    seenFiles.add(fp);
                    emitFile(fp, st);
                } else if (prev && prev.size === st.size && prev.mtimeMs === st.mtimeMs) {
                    pending.delete(fp);
                    seenFiles.add(fp);
                    emitFile(fp, st);
                } else {
                    pending.set(fp, { size: st.size, mtimeMs: st.mtimeMs });
                }
            }
            for (const fp of Array.from(pending.keys())) {
                if (!present.has(fp.toLowerCase())) pending.delete(fp);
            }
        }

        async function flushResults() {
            if (settled || finalizing) return false;
            finalizing = true;
            clearInterval(pollTimer);
            await polling;
            await poll(true).catch(() => {});
            return !settled;
        }

        async function readLogTail() {
            try {
                const logFile = path.join(workDir, 'photorec.log');
                const text = await fs.promises.readFile(logFile, 'utf8');
                const lines = text.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
                const tail = lines.slice(-8).join(' | ');
                return { text, tail };
            } catch (e) {
                return { text: '', tail: '' };
            }
        }

        try {
            child = spawn(PHOTOREC_EXE, args, {
                cwd: workDir,
                env: {
                    ...process.env,
                    LANG: 'en_US.UTF-8',
                    LC_ALL: 'en_US.UTF-8',
                    __COMPAT_LAYER: process.env.__COMPAT_LAYER || 'RunAsInvoker'
                },
                windowsHide: true
            });
        } catch (e) {
            finish({ success: false, count: 0, error: 'Không chạy được PhotoRec: ' + e.message });
            return;
        }

        activeJob = {
            finish,
            stop: (reason) => {
                if (stopReason) return;
                stopReason = reason || 'user';
                killProcessTree(child && child.pid);
                // Safety: resolve even if the close event never arrives.
                setTimeout(async () => {
                    if (await flushResults()) {
                        finish({
                            success: stopReason !== 'timeout',
                            stopped: stopReason === 'user',
                            timedOut: stopReason === 'timeout',
                            count: emitted,
                            bytes: emittedBytes,
                            outputDir: outputDir || (basePath + '.1'),
                            error: stopReason === 'timeout' ? 'PhotoRec chạy quá lâu nên đã tự dừng.' : ''
                        });
                    }
                }, 5000);
            }
        };

        killTimer = setTimeout(() => {
            if (activeJob) activeJob.stop('timeout');
        }, timeoutMs);

        child.stdout && child.stdout.setEncoding('utf8');
        child.stderr && child.stderr.setEncoding('utf8');
        child.stdout && child.stdout.on('data', d => { if (stdout.length < 4000) stdout += d; });
        child.stderr && child.stderr.on('data', d => { if (stderr.length < 4000) stderr += d; });

        const startedStamp = Date.now();
        pollTimer = setInterval(async () => {
            if (settled || finalizing || polling) return;
            polling = poll(false).catch(() => {});
            await polling;
            polling = null;
            if (settled || finalizing) return;
            const elapsedSec = Math.round((Date.now() - startedStamp) / 1000);
            try {
                emitProgress({
                    count: emitted,
                    bytes: emittedBytes,
                    elapsedSec,
                    outputDir: outputDir || (basePath + '.1'),
                    phase: 'carving'
                });
            } catch (e) {}
        }, 700);

        child.on('error', (err) => {
            finish({ success: false, count: emitted, error: 'Không chạy được PhotoRec: ' + err.message });
        });

        child.on('close', async (code) => {
            if (!(await flushResults())) return;
            const elapsedSec = Math.round((Date.now() - startedStamp) / 1000);
            const log = await readLogTail();
            if (stopReason === 'user') {
                finish({
                    success: true, stopped: true, count: emitted, bytes: emittedBytes,
                    outputDir: outputDir || (basePath + '.1'), elapsedSec
                });
                return;
            }
            if (stopReason === 'timeout') {
                finish({
                    success: false, timedOut: true, count: emitted, bytes: emittedBytes,
                    outputDir: outputDir || (basePath + '.1'), elapsedSec,
                    error: 'PhotoRec chạy quá thời gian cho phép nên đã tự dừng.'
                });
                return;
            }
            const logNormal = /PhotoRec exited normally/i.test(log.text);
            if (code === 0 || logNormal) {
                finish({
                    success: true, stopped: false, count: emitted, bytes: emittedBytes,
                    outputDir: outputDir || (basePath + '.1'), elapsedSec, logTail: log.tail
                });
                return;
            }
            // Non-zero exit: surface a friendly explanation when the log mentions privileges.
            const details = log.tail || stderr.trim() || stdout.trim();
            const denied = /admin|privilege|denied|refused|can't open|error opening/i.test(details);
            finish({
                success: false, count: emitted, bytes: emittedBytes, elapsedSec,
                outputDir: outputDir || (basePath + '.1'),
                error: denied
                    ? 'PhotoRec không thể mở ổ đĩa. Hãy chạy ứng dụng với quyền Administrator rồi thử lại.'
                    : 'PhotoRec kết thúc bất thường (mã ' + code + ').' + (details ? ' Chi tiết: ' + details : ''),
                logTail: log.tail
            });
        });
    });
}

function stopPhotoRecJob(reason) {
    if (!activeJob) return { success: false, running: false };
    try { activeJob.stop(reason || 'user'); } catch (e) {}
    return { success: true, running: true };
}

function isPhotoRecRunning() {
    return !!activeJob;
}

module.exports = {
    PHOTOREC_EXE,
    FORMAT_GROUPS,
    ALLOWED_FORMATS,
    buildFileOpt,
    buildCommand,
    startPhotoRecJob,
    stopPhotoRecJob,
    isPhotoRecRunning
};
