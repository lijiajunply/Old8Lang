| Kind | Config | Workers | P50 med (ms; probe=µs) | P95 med | Throughput med (msg/s) | B/msg med | All 3 rounds integrity |
|---|---|---:|---:|---:|---:|---:|---|
| batch | Strong_40k | 1P+1C | 36.68 | 60.03 | 1,090,623 | 194.7 | PASS |
| batch | Strong_40k | 2P+2C | 29.76 | 33.56 | 1,344,023 | 184.9 | PASS |
| batch | Strong_40k | 4P+4C | 23.50 | 24.98 | 1,702,273 | 166.3 | PASS |
| batch | Strong_40k | 8P+8C | 23.88 | 25.50 | 1,675,322 | 163.4 | PASS |
| batch | Weak_10kPerWorker | 1P+1C | 3.45 | 4.41 | 2,899,475 | 162.9 | PASS |
| batch | Weak_10kPerWorker | 2P+2C | 9.76 | 11.76 | 2,049,033 | 168.0 | PASS |
| batch | Weak_10kPerWorker | 4P+4C | 22.20 | 24.39 | 1,801,672 | 167.0 | PASS |
| batch | Weak_10kPerWorker | 8P+8C | 45.24 | 47.68 | 1,768,397 | 165.0 | PASS |
| probe | ResourceManager.Channel | 1P+1C | 188.96 | 192.92 | 5,016,303 | - | PASS |
| probe | ResourceManager.Channel | 2P+2C | 265.67 | 454.17 | 2,897,081 | - | PASS |
| probe | ResourceManager.Channel | 4P+4C | 280.62 | 816.79 | 1,321,790 | - | PASS |
