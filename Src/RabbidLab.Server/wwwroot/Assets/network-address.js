// Network: IPv4 addresses as numbers, to count through a range
(() => {
  const R = window.RabbidLab;
  const BYTES = [16777216, 65536, 256, 1];

  const toNumber = (address) => String(address).split('.').reduce((total, part) => total * 256 + Number(part), 0);
  const toText = (number) => BYTES.map((unit) => Math.floor(number / unit) % 256).join('.');

  // where a range starts, the first address to use in it, and how many there are
  function readRange(cidr) {
    const [address, bits] = cidr.split('/');
    const size = 2 ** (32 - Number(bits));
    const start = Math.floor(toNumber(address) / size) * size;
    return { start, first: start + 1, count: Math.max(1, size - 2) };
  }

  function contains(cidr, address) {
    const { first, count } = readRange(cidr);
    const number = toNumber(address);
    return number >= first && number < first + count;
  }

  R.network = {
    address: { toNumber, toText, readRange, contains },
  };
})();
