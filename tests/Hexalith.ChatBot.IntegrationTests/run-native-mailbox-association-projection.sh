#!/usr/bin/env bash
set -euo pipefail

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
configuration=${CHATBOT_TEST_CONFIGURATION:-Debug}
scratch=$(mktemp -d)
instance="chatbot-mail-assoc-$(basename "$scratch" | tr '[:upper:].' '[:lower:]-')"
redis="$instance-redis"
test_container="$instance-test"
alpha="qualification-alpha"
beta="qualification-beta"

cleanup() {
    docker rm -f "$test_container" "$instance-alpha" "$instance-beta" "$redis" >/dev/null 2>&1 || true
    docker network rm "$instance" >/dev/null 2>&1 || true
    rm -rf -- "$scratch"
}
trap cleanup EXIT

password() {
    python3 -c 'import secrets; print(secrets.token_hex(24))'
}

# Disposable credentials are independent even though the Docker network shares one Redis process.
alpha_state=$(password)
beta_state=$(password)
alpha_pubsub=$(password)
beta_pubsub=$(password)
admin=$(password)
export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_TOKEN
HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_TOKEN=$(password)
export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_PORT=5017

redis_cli() {
    local user=$1 secret=$2
    shift 2
    docker exec -e REDISCLI_AUTH="$secret" "$redis" redis-cli --no-auth-warning --raw --user "$user" "$@"
}

fail() {
    printf '%s\n' "$1" >&2
    exit 1
}

docker network create "$instance" >/dev/null
docker run -d --network "$instance" --name "$redis" redis:7-alpine \
    redis-server --save '' --appendonly no --requirepass "$admin" >/dev/null
for (( attempt=0; attempt<30; attempt++ )); do
    if [[ $(redis_cli default "$admin" PING 2>/dev/null || true) == PONG ]]; then
        break
    fi
    sleep 1
done
[[ $(redis_cli default "$admin" PING) == PONG ]] || fail 'The disposable Redis provider did not become ready.'

create_acl() {
    local tenant=$1 state_secret=$2 pubsub_secret=$3 topic="$1.chatbot.events"
    # Dapr's name prefix is physically applied by Redis ACL. The identity can use only its own keys.
    [[ $(redis_cli default "$admin" ACL SETUSER "$tenant-state" reset on ">$state_secret" \
        "~mailbox-association-$tenant||*" resetchannels \
        +ping +hello +info '+client|setinfo' '+client|setname' \
        +get +mget +set +mset +del +exists +type +hgetall +hget +hset +hdel +hmget +hexists \
        +watch +unwatch +multi +exec +discard +eval +evalsha '+script|load' '+script|exists' \
        +pexpire +expire +ttl +pttl) == OK ]] || fail 'Could not configure a tenant state ACL.'
    # Redis Streams topics are keys, not Redis channels. Restrict both namespaces to the same topic.
    [[ $(redis_cli default "$admin" ACL SETUSER "$tenant-pubsub" reset on ">$pubsub_secret" \
        "~$topic" resetchannels "&$topic" \
        +ping +hello +info '+client|setinfo' '+client|setname' +publish +subscribe \
        +xadd +xgroup +xread +xreadgroup +xack +xdel +xpending +xclaim +xautoclaim +xtrim +xinfo +xlen \
        +expire +pexpire +ttl) == OK ]] || fail 'Could not configure a tenant topic ACL.'
}

create_sidecar() {
    local tenant=$1 slot=$2 state_secret=$3 pubsub_secret=$4 topic="$1.chatbot.events"
    local component_dir="$scratch/$slot" name="$instance-$slot"
    mkdir -m 0755 "$component_dir"
    cat > "$component_dir/state.yaml" <<EOF
apiVersion: dapr.io/v1alpha1
kind: Component
metadata:
  name: mailbox-association-$tenant
spec:
  type: state.redis
  version: v1
  metadata:
    - name: redisHost
      value: "$redis:6379"
    - name: redisUsername
      value: "$tenant-state"
    - name: redisPassword
      value: "$state_secret"
    - name: keyPrefix
      value: "name"
scopes:
  - $tenant
EOF
    cat > "$component_dir/pubsub.yaml" <<EOF
apiVersion: dapr.io/v1alpha1
kind: Component
metadata:
  name: mailbox-association-pubsub-$tenant
spec:
  type: pubsub.redis
  version: v1
  metadata:
    - name: redisHost
      value: "$redis:6379"
    - name: redisUsername
      value: "$tenant-pubsub"
    - name: redisPassword
      value: "$pubsub_secret"
    - name: consumerID
      value: "$tenant"
    - name: allowedTopics
      value: "$topic"
    - name: publishingScopes
      value: "$tenant=$topic"
    - name: subscriptionScopes
      value: "$tenant=$topic"
scopes:
  - $tenant
EOF
    chmod 0644 "$component_dir/"*.yaml
    local -a docker_options=() app_options=()
    if [[ "$slot" == alpha ]]; then
        docker_options=(-e "APP_API_TOKEN=$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_TOKEN")
        app_options=(--app-channel-address "$test_container" --app-port "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_PORT")
    fi
    docker create --network "$instance" --name "$name" -p 127.0.0.1::3500 -p 127.0.0.1::50001 "${docker_options[@]}" \
        daprio/daprd:1.19.3 ./daprd --app-id "$tenant" --dapr-listen-addresses 0.0.0.0 --resources-path /components "${app_options[@]}" >/dev/null
    docker cp "$component_dir/." "$name:/components"
    docker start "$name" >/dev/null
}

create_acl "$alpha" "$alpha_state" "$alpha_pubsub"
create_acl "$beta" "$beta_state" "$beta_pubsub"
create_sidecar "$alpha" alpha "$alpha_state" "$alpha_pubsub"
create_sidecar "$beta" beta "$beta_state" "$beta_pubsub"

export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_HTTP="http://$(docker port "$instance-alpha" 3500/tcp)"
export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_GRPC="http://$(docker port "$instance-alpha" 50001/tcp)"
export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_HTTP="http://$(docker port "$instance-beta" 3500/tcp)"
export HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_GRPC="http://$(docker port "$instance-beta" 50001/tcp)"

for url in "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_HTTP" "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_HTTP"; do
    curl --retry 30 --retry-delay 1 --retry-all-errors --fail --silent --show-error \
        "$url/v1.0/healthz/outbound" >/dev/null
done

seed_probe() {
    local url=$1 tenant=$2 store="mailbox-association-$2" pubsub="mailbox-association-pubsub-$2"
    curl --fail --silent --show-error -H 'content-type: application/json' \
        --data "[{\"key\":\"native-proof\",\"value\":{\"owner\":\"$tenant\"}}]" "$url/v1.0/state/$store"
    curl --fail --silent --show-error -H 'content-type: application/json' \
        --data "{\"metadata\":{\"tenantId\":\"$tenant\",\"domain\":\"chatbot\",\"eventTypeName\":\"fixture.IsolationProbe\"}}" \
        "$url/v1.0/publish/$pubsub/$tenant.chatbot.events"
    curl --fail --silent --show-error "$url/v1.0/state/$store/native-proof" |
        python3 -c 'import json,sys; assert json.load(sys.stdin) == {"owner": sys.argv[1]}' "$tenant"
}

seed_probe "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_HTTP" "$alpha"
seed_probe "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_HTTP" "$beta"

assert_native_and_subscription_denials() {
    local owner=$1 intruder=$2 owner_state=$3 foreign_state=$4 owner_topic=$5 foreign_topic=$6 foreign_dapr=$7
    local key="mailbox-association-$owner||native-proof" topic="$owner.chatbot.events" denial status
    [[ $(redis_cli "$owner-state" "$owner_state" EXISTS "$key") == 1 ]] || fail 'Native provider could not prove the owner state key exists.'
    denial=$(redis_cli "$intruder-state" "$foreign_state" GET "$key" 2>&1 || true)
    [[ "$denial" == NOPERM* ]] || fail 'Foreign Redis state credential did not receive NOPERM for the known owner key.'
    status=$(curl --silent --show-error --output "$scratch/foreign-response" --write-out '%{http_code}' \
        "$foreign_dapr/v1.0/state/mailbox-association-$owner/native-proof")
    [[ "$status" == 400 ]] && rg -q 'ERR_STATE_STORE_NOT_FOUND' "$scratch/foreign-response" ||
        fail "Dapr foreign state component was not denied as unbound (HTTP $status)."

    [[ $(redis_cli "$owner-pubsub" "$owner_topic" XREAD COUNT 1 STREAMS "$topic" 0) == "$topic"* ]] ||
        fail 'Native provider could not prove the owner can consume a message from its topic.'
    denial=$(redis_cli "$intruder-pubsub" "$foreign_topic" XREAD COUNT 1 STREAMS "$topic" 0 2>&1 || true)
    [[ "$denial" == NOPERM* ]] || fail 'Foreign Redis topic credential did not receive NOPERM for the known owner stream.'
    [[ $(redis_cli "$owner-pubsub" "$owner_topic" PUBLISH "$topic" native-proof) == 0 ]] || fail 'The owner Redis topic channel is not usable.'
    denial=$(redis_cli "$intruder-pubsub" "$foreign_topic" PUBLISH "$topic" native-proof 2>&1 || true)
    [[ "$denial" == NOPERM* ]] || fail 'Foreign Redis topic credential did not receive NOPERM on the owner channel.'
    status=$(curl --silent --show-error --output "$scratch/foreign-response" --write-out '%{http_code}' \
        -H 'content-type: application/json' --data '{"kind":"foreign-topic-probe"}' \
        "$foreign_dapr/v1.0/publish/mailbox-association-pubsub-$intruder/$topic")
    [[ "$status" == 403 ]] || fail "Dapr foreign topic probe returned HTTP $status instead of 403."
}

assert_native_and_subscription_denials "$alpha" "$beta" "$alpha_state" "$beta_state" "$alpha_pubsub" "$beta_pubsub" "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_HTTP"
assert_native_and_subscription_denials "$beta" "$alpha" "$beta_state" "$alpha_state" "$beta_pubsub" "$alpha_pubsub" "$HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_HTTP"
printf 'Both tenant-native Redis state, stream, and channel ACLs and Dapr foreign store/topic denials passed.\n'

# Keep the app and both native sidecars on the private network so Dapr does not depend on host/VM callback forwarding.
test_output="$root/tests/Hexalith.ChatBot.IntegrationTests/bin/$configuration/net11.0"
[[ -f "$test_output/Hexalith.ChatBot.IntegrationTests.dll" ]] || fail 'Build the integration project before starting native qualification.'
docker create --network "$instance" --name "$test_container" --workdir /suite \
    -e "HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_HTTP=http://$instance-alpha:3500" \
    -e "HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_GRPC=http://$instance-alpha:50001" \
    -e "HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_GRPC=http://$instance-beta:50001" \
    -e HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_PORT -e HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_TOKEN \
    mcr.microsoft.com/dotnet/sdk:11.0.100 dotnet /suite/Hexalith.ChatBot.IntegrationTests.dll \
    -showLiveOutput -class Hexalith.ChatBot.IntegrationTests.Recovery.NativeMailboxAssociationProjectionTests -result-ctrf /suite/results.json >/dev/null
tar -C "$test_output" --exclude='./.playwright' -cf - . | docker cp - "$test_container:/suite"
docker start -a "$test_container"
docker cp "$test_container:/suite/results.json" "$scratch/results.json"
python3 - "$scratch/results.json" <<'PY'
import json
import sys
with open(sys.argv[1], encoding="utf-8") as report:
    cases = json.load(report)["results"]["tests"]
if len(cases) != 1 or cases[0]["status"] != "passed":
    raise SystemExit("The native mailbox association integration case must pass with zero skips.")
PY

assert_actual_row_boundary() {
    local owner=$1 intruder=$2 owner_secret=$3 foreign_secret=$4 denial
    local key="mailbox-association-$owner||$owner:chatbot:01ARZ3NDEKTSV4RRFFQ69G5FAZ:mailbox-association-context:v1"
    [[ $(redis_cli "$owner-state" "$owner_secret" EXISTS "$key") == 1 ]] || fail 'The verified projection row no longer exists.'
    denial=$(redis_cli "$intruder-state" "$foreign_secret" GET "$key" 2>&1 || true)
    [[ "$denial" == NOPERM* ]] || fail 'The provider did not deny foreign reads of the actual projection row.'
    denial=$(redis_cli "$intruder-state" "$foreign_secret" SET "$key" unauthorized-probe 2>&1 || true)
    [[ "$denial" == NOPERM* ]] || fail 'The provider did not deny foreign writes to the actual projection row.'
}
assert_actual_row_boundary "$alpha" "$beta" "$alpha_state" "$beta_state"
assert_actual_row_boundary "$beta" "$alpha" "$beta_state" "$alpha_state"
printf 'Both persisted projection rows were owner-visible and denied by native foreign read/write credentials.\n'
