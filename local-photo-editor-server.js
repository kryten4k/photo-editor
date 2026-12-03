'use strict';

const http = require('http');
const fs = require('fs');
const path = require('path');
const { spawn } = require('child_process');

const HOST = '127.0.0.1';
const PORT = 51283;
const PAGE = path.join(__dirname, 'local-photo-editor.html');
const APP_URL = `http://${HOST}:${PORT}/`;

const server = http.createServer((request, response) => {
  const requestUrl = new URL(request.url, APP_URL);
  if (requestUrl.pathname !== '/' && requestUrl.pathname !== '/local-photo-editor.html') {
    response.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
    response.end('Not found');
    return;
  }

  fs.readFile(PAGE, (error, contents) => {
    if (error) {
      response.writeHead(500, { 'Content-Type': 'text/plain; charset=utf-8' });
      response.end('Could not read the Local Photo Editor page.');
      return;
    }
    response.writeHead(200, {
      'Content-Type': 'text/html; charset=utf-8',
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
      'Referrer-Policy': 'no-referrer'
    });
    response.end(contents);
  });
});

server.on('error', error => {
  if (error.code === 'EADDRINUSE') {
    console.log(`The local editor server is already running at ${APP_URL}`);
    openBrowser();
    return;
  }
  console.error('Could not start the local editor server:', error.message);
  process.exitCode = 1;
});

function openBrowser() {
  const child = spawn('cmd.exe', ['/d', '/c', 'start', '', APP_URL], {
    detached: true,
    stdio: 'ignore',
    windowsHide: true
  });
  child.unref();
}

server.listen(PORT, HOST, () => {
  console.log(`Local Photo Editor is running at ${APP_URL}`);
  console.log('Photos are opened by your browser and are not sent to a network service.');
  console.log('Leave this window open while using the editor. Press Ctrl+C to stop it.');
  openBrowser();
});
