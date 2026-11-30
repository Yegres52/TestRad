#!/bin/sh
cd "$(dirname "$0")"
./SignalServer --urls http://localhost:5180 &
server_pid=$!
trap 'kill "$server_pid" 2>/dev/null || true' EXIT
sleep 2
open http://localhost:5180
wait "$server_pid"
