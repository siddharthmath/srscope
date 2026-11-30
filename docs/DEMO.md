# Five-minute SRScope demo

Run the dashboard and open it in a browser. Keep a sender and receiver pointed through proxy UDP 5001 to receiver UDP 5000. Each transfer below can use the built-in demo buttons or the CLI with matching options.

1. **Clean transfer (1 minute):** set forward and reverse loss to 0%. Send a file and confirm both sides print the same SHA-256 and the dashboard marks completion.
2. **30% loss (1 minute):** set both directions to 30%. Send again; point out dropped packets, timeouts, retransmissions, and the receiver's selective buffering.
3. **ACK-only loss (1 minute):** restore forward loss to 0% and set reverse loss to 30%. Show how lost ACKs cause retransmission and duplicate handling.
4. **Corrupted packet (1 minute):** restore loss to 0% and enable corruption in one direction. Show checksum failure followed by successful retransmission.
5. **SR vs GBN (1 minute):** use Compare with the same seed and 30% bidirectional loss. Compare completion, retransmissions, and window movement for the two modes.

Use the same payload for each comparison. The clients print byte counts and SHA-256 hashes at completion.
