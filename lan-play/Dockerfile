# switch-lan-play 客户端（原生 ARM64 编译）
# 运行环境：树莓派 linux/arm64 + network_mode: host + NET_ADMIN/NET_RAW
FROM ubuntu:24.04 AS builder

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update && apt-get install -y --no-install-recommends \
        build-essential \
        cmake \
        git \
        libpcap-dev \
        libuv1-dev \
        ca-certificates \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /src
RUN git clone --recursive --depth 1 https://github.com/spacemeowx2/switch-lan-play.git . \
    && mkdir build && cd build \
    && cmake .. \
    && make -j"$(nproc)"

FROM ubuntu:24.04

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update && apt-get install -y --no-install-recommends \
        libpcap0.8 \
        libuv1t64 \
        ca-certificates \
        iproute2 \
        net-tools \
        tcpdump \
    && rm -rf /var/lib/apt/lists/*

COPY --from=builder /src/build/src/lan-play /usr/local/bin/lan-play
COPY entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh /usr/local/bin/lan-play

ENTRYPOINT ["/entrypoint.sh"]
