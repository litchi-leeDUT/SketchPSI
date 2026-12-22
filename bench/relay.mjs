// Trusted loopback relay for controlled rate/RTT experiments.
// Usage: node relay.mjs <listenPort> <targetPort> <mbps> <rttMs> [duplex]
import net from 'node:net';

const [listenPort, targetPort, rate, rtt, duplexArg] = process.argv.slice(2);
const rateN = Number(rate), rttN = Number(rtt || 0);
const duplex = duplexArg === '1' || duplexArg === 'true';
if (!(rateN > 0)) throw new Error('rate required');
const next = [0, 0], chain = [Promise.resolve(), Promise.resolve()];
let up = 0, down = 0, start = Infinity, last = 0, peers = new Set();

function link(a, b, fromX) {
  a.setNoDelay(true);
  a.on('error', () => b.destroy());
  a.on('data', buf => {
    if (fromX) up += buf.length; else down += buf.length;
    const now = performance.now();
    start = Math.min(start, now);
    const lane = Number(duplex && fromX);
    next[lane] = Math.max(now, next[lane]) + buf.length * 0.008 / rateN;
    const due = next[lane] + rttN / 2;
    chain[lane] = chain[lane].then(() => new Promise(res => {
      const write = () => {
        const wait = due - performance.now();
        if (wait > 0) { setTimeout(write, Math.max(1, Math.floor(wait))); return; }
        last = performance.now();
        b.write(buf);
        res();
      };
      write();
    }));
  });
}

const srv = net.createServer({ allowHalfOpen: true }, a => {
  srv.close();
  peers.add(a);
  a.pause();
  const tstr = String(targetPort);
  const sep = tstr.lastIndexOf(':');
  const tHost = sep >= 0 ? tstr.slice(0, sep) : '127.0.0.1';
  const tPort = Number(sep >= 0 ? tstr.slice(sep + 1) : tstr);
  const b = net.createConnection({ host: tHost, port: tPort, allowHalfOpen: true });
  let tries = 0;
  const open = () => {
    b.once('error', () => { b.destroy(); if (++tries < 150) setTimeout(open, 100); else a.destroy(); });
    b.once('connect', () => {
      peers.add(b);
      link(a, b, true);
      link(b, a, false);
      a.resume();
    });
  };
  open();
});
srv.once('error', err => { console.error(err); process.exit(1); });
srv.listen(Number(listenPort), '127.0.0.1', () => console.log('READY'));
process.on('SIGTERM', () => { for (const p of peers) p.destroy(); process.exit(0); });
