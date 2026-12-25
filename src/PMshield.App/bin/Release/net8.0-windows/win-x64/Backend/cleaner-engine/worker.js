'use strict';

const { parentPort, workerData } = require('node:worker_threads');
const { createCleanerService } = require('./index.js');

const cleaner = createCleanerService({
    dataDir: workerData.dataDir,
    emit: (channel, payload) => parentPort.postMessage({ channel, payload })
});

parentPort.on('message', async ({ id, method, args }) => {
    try {
        const result = await cleaner[method](...args);
        parentPort.postMessage({ id, result });
    } catch (error) {
        parentPort.postMessage({ id, error: error.message || String(error) });
    }
});
