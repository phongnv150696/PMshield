'use strict';

const path = require('path');
const readline = require('readline');

function send(message) {
    process.stdout.write(JSON.stringify(message) + '\n');
}

if (process.argv[2] === 'cleaner') {
    const { createCleanerService } = require('./cleaner-engine');
    const cleaner = createCleanerService({
        dataDir: process.argv[3],
        appDir: path.dirname(__dirname),
        emit: (_, progress) => send({ progress })
    });
    const commands = new Set(['loadCatalog', 'analyze', 'clean', 'getSettings',
        'setSettings', 'getHistory', 'clearHistory']);
    const input = readline.createInterface({ input: process.stdin, terminal: false });
    let busy = false;

    input.on('line', async (line) => {
        try {
            const { method, args } = JSON.parse(line);
            if (busy || !commands.has(method) || !Array.isArray(args)) {
                throw new Error('Yêu cầu dọn dẹp không hợp lệ.');
            }
            busy = true;
            try {
                const result = await cleaner[method](...args);
                send({ result });
            } finally {
                busy = false;
            }
        } catch (error) {
            send({ error: error.message });
        }
    });
} else if (process.argv[2] === 'photorec') {
    const { startPhotoRecJob } = require('./photorec-runner');
    const [, , , drive, scratch, formatGroup, space] = process.argv;
    if (!/^[A-Z]:\\$/i.test(drive) || !scratch) process.exit(2);

    startPhotoRecJob({
        device: '\\\\.\\' + drive.slice(0, 2),
        baseDir: scratch,
        workDir: scratch,
        baseName: 'ket-qua',
        formatGroup,
        wholeSpace: space === 'whole',
        emitItem: item => send({ item }),
        emitProgress: progress => send({ progress })
    }).then(result => send({ result })).catch(error => {
        send({ error: error.message });
        process.exitCode = 1;
    });
} else {
    process.exitCode = 2;
}
