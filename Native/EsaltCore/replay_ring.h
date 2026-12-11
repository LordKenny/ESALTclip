#pragma once
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <deque>
#include <memory>
#include <new>
#include <stdexcept>
#include <vector>
class ReplayRing {
    struct Gop { uint64_t first, frames; uint32_t offset, bytes; std::vector<uint32_t> sizes; };
    std::unique_ptr<uint8_t[]> storage_;
    std::deque<Gop> gops_;
    uint32_t capacity_, limit_, used_{}, tail_{};
    uint64_t duration_, last_{}, discarded_{};
    bool seen_{};
    void evict() noexcept {
        used_-=gops_.front().bytes;
        discarded_+=gops_.front().frames;
        gops_.pop_front();
    }
    void clear() noexcept { while(!gops_.empty()) evict(); tail_=0; }
    // Preserve all retained GOPs while increasing the backing storage.
    // On allocation failure, keep the old buffer and resume bounded eviction.
    void grow(uint32_t extra) noexcept {
        uint64_t need=uint64_t(used_)+extra;
        if(need<=capacity_||capacity_>=limit_)return;
        uint64_t desired=std::max(need,uint64_t(capacity_)+capacity_/2+1);
        auto next=uint32_t(std::min<uint64_t>(limit_,desired));
        if(next<need)return;
        auto replacement=std::unique_ptr<uint8_t[]>(new(std::nothrow) uint8_t[next]);
        if(!replacement){limit_=capacity_;return;}
        if(used_){
            auto first=std::min(used_,capacity_-gops_.front().offset);
            std::memcpy(replacement.get(),storage_.get()+gops_.front().offset,first);
            if(first<used_)std::memcpy(replacement.get()+first,storage_.get(),used_-first);
        }
        uint32_t offset=0;
        for(auto& g:gops_){g.offset=offset;offset+=g.bytes;}
        storage_=std::move(replacement);capacity_=next;tail_=used_;
    }
public:
    struct Stats { uint64_t first,last,frames,discarded; uint32_t bytes,capacity,gops; };
    ReplayRing(uint32_t capacity,uint64_t duration,uint32_t limit=0):
        storage_(new uint8_t[capacity]),capacity_(capacity),limit_(limit?limit:capacity),duration_(duration) {
        if(!capacity || !duration || limit_<capacity) throw std::invalid_argument("replay size");
    }
    // False means dropped; next IDR can restart the ring.
    bool push(const uint8_t* data,uint32_t n,uint64_t frame,bool idr) {
        if(!data || !n) return false;
        if(seen_ && (last_==UINT64_MAX || frame!=last_+1)) clear();
        seen_=true; last_=frame;
        if(!idr && gops_.empty()) { ++discarded_; return false; }
        // Expire old GOPs before considering growth. A full buffer that
        // already spans the requested duration should not grow needlessly.
        uint64_t cutoff=frame>=duration_-1 ? frame-(duration_-1) : 0;
        while(gops_.size()>1 && gops_[1].first<=cutoff) evict();
        if(idr && frame<=cutoff)clear();
        grow(n);
        if(n>capacity_) { clear(); ++discarded_; return false; }
        if(idr) gops_.push_back({frame,0,tail_,0});
        // Only discard complete GOPs; never keep an undecodable suffix.
        while(n>capacity_-used_ && gops_.size()>1) evict();
        if(n>capacity_-used_) { clear(); ++discarded_; return false; }
        gops_.back().sizes.push_back(n);
        uint32_t first=std::min(n,capacity_-tail_);
        std::memcpy(storage_.get()+tail_,data,first);
        if(n>first) std::memcpy(storage_.get(),data+first,n-first);
        tail_=static_cast<uint32_t>((uint64_t(tail_)+n)%capacity_);
        used_+=n; gops_.back().bytes+=n; ++gops_.back().frames;
        // Keep the IDR immediately preceding the requested duration, when available.
        while(gops_.size()>1 && gops_[1].first<=cutoff) evict();
        return true;
    }
    Stats stats() const noexcept {
        if(gops_.empty()) return {0,0,0,discarded_,0,capacity_,0};
        return {gops_.front().first,last_,last_-gops_.front().first+1,discarded_,
            used_,capacity_,static_cast<uint32_t>(gops_.size())};
    }
    // Immutable export snapshot: copy compressed payload in at most two
    // spans, then rebase GOP offsets. No packet-by-packet reinsertions.
    std::unique_ptr<ReplayRing> snapshot() const {
        if(gops_.empty()||!used_)return {};
        auto copy=std::make_unique<ReplayRing>(used_,duration_);
        uint32_t first=std::min(used_,capacity_-gops_.front().offset);
        std::memcpy(copy->storage_.get(),storage_.get()+gops_.front().offset,first);
        if(first<used_)std::memcpy(copy->storage_.get()+first,storage_.get(),used_-first);
        copy->gops_=gops_;
        uint32_t offset=0;
        for(auto& g:copy->gops_){g.offset=offset;offset+=g.bytes;}
        copy->used_=used_;
        copy->tail_=0; // the compact snapshot is initially full
        copy->last_=last_;copy->seen_=seen_;copy->discarded_=discarded_;
        return copy;
    }
    template<class Sink> bool packets(Sink sink) const {
        if(gops_.empty()) return false;
        for(const auto& g:gops_) {
            uint32_t offset=g.offset;
            uint64_t frame=g.first;
            for(uint32_t n:g.sizes) {
                uint32_t first=std::min(n,capacity_-offset);
                if(!sink(storage_.get()+offset,first,storage_.get(),n-first,frame,frame==g.first)) return false;
                offset=static_cast<uint32_t>((uint64_t(offset)+n)%capacity_);
                ++frame;
            }
        }
        return true;
    }
    // Caller serializes access; callback must not reenter this ring.
    template<class Sink> bool write(Sink sink) const {
        if(gops_.empty()) return false;
        uint32_t offset=gops_.front().offset;
        uint32_t first=std::min(used_,capacity_-offset);
        return sink(storage_.get()+offset,first) &&
            (used_==first || sink(storage_.get(),used_-first));
    }
};
