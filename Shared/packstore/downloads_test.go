package main

import (
	"context"
	"crypto/tls"
	"errors"
	"fmt"
	"io"
	"log"
	"maps"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"
)

// patience is that of the connections in these tests.
var patience = 400 * time.Millisecond

// artworkHost is a stand-in for GitHub's raw files that the client reaches as it does the real one: over TLS, with HTTP/2 or
// only HTTP/1.1. It counts what it is asked.
type artworkHost struct {
	*httptest.Server
	lock sync.Mutex
	// How often it was asked for each file, how many requests are open, and the most there were.
	asked      map[string]int
	open, most int
	// How often a connection was opened.
	connections int
}

func (h *artworkHost) count(what func()) {
	h.lock.Lock()
	defer h.lock.Unlock()
	what()
}

// newArtworkHost starts one. answer may do something else with a file than give it, the nth time it is asked for: it returns
// false where the file is to come.
func newArtworkHost(t *testing.T, http2 bool, answer func(h *artworkHost, w http.ResponseWriter, r *http.Request, file string, nth int) bool) *artworkHost {
	h := &artworkHost{asked: map[string]int{}}
	h.Server = httptest.NewUnstartedServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		file, nth := path.Base(r.URL.Path), 0
		h.count(func() {
			h.asked[file]++
			nth = h.asked[file]
			h.open++
			h.most = max(h.most, h.open)
		})
		defer h.count(func() { h.open-- })
		if !answer(h, w, r, file, nth) {
			io.WriteString(w, "art "+file)
		}
	}))
	h.Config.ConnState = func(_ net.Conn, state http.ConnState) {
		if state == http.StateNew {
			h.count(func() { h.connections++ })
		}
	}
	h.Config.ErrorLog = log.New(io.Discard, "", 0)
	h.EnableHTTP2 = http2
	h.StartTLS()
	old, paused := client, pauses
	client, pauses = newClient(patience), make([]time.Duration, len(pauses))
	// Only the address and the certificate are other ones.
	line := client.Transport.(*http.Transport)
	dial := line.DialContext
	line.DialContext = func(ctx context.Context, network, _ string) (net.Conn, error) {
		return dial(ctx, network, h.Listener.Addr().String())
	}
	line.TLSClientConfig = &tls.Config{InsecureSkipVerify: true}
	t.Cleanup(func() {
		client, pauses = old, paused
		line.CloseIdleConnections()
		h.Close()
	})
	return h
}

// files are this many files of a pack.
func files(n int) []asset {
	var assets []asset
	for i := range n {
		file := fmt.Sprintf("%02d.webp", i)
		assets = append(assets, asset{Blob: blob("art " + file), File: file, Source: file, Hash: "-"})
	}
	return assets
}

// fetch downloads this many files. It tells how often each of them was asked for, and how often all were.
func (h *artworkHost) fetch(t *testing.T, n int) (asked map[string]int, total int, err error) {
	t.Helper()
	assets, stage := files(n), t.TempDir()
	err = fetchAll(strings.Repeat("1", 40), assets, stage)
	for _, a := range assets {
		if b, _ := os.ReadFile(filepath.Join(stage, a.File)); err == nil && !sameBlob(b, a) {
			t.Errorf("%s did not come whole: %q", a.File, b)
		}
	}
	h.count(func() { asked = maps.Clone(h.asked) })
	for _, n := range asked {
		total += n
	}
	return asked, total, err
}

// Sixteen files are asked for at once, over the one connection that the first of them opened. HTTP/1.1 carries one at a time:
// there eight connections are open, and no more.
func TestDownloadConnections(t *testing.T) {
	for _, c := range []struct {
		http2 bool
		most  int
	}{{true, 16}, {false, 8}} {
		t.Run(fmt.Sprintf("HTTP/2 %t", c.http2), func(t *testing.T) {
			// It answers once as many files are asked for as there can be, or when no more come.
			h := newArtworkHost(t, c.http2, func(h *artworkHost, _ http.ResponseWriter, _ *http.Request, _ string, _ int) bool {
				for begun, full := time.Now(), false; !full && time.Since(begun) < patience/4; time.Sleep(time.Millisecond) {
					h.count(func() { full = h.open >= c.most })
				}
				return false
			})
			_, total, err := h.fetch(t, 60)
			h.count(func() {
				if err != nil || total != 60 || h.most != c.most || (c.http2 && h.connections != 1) {
					t.Fatalf("%v: %d requests, %d at once over %d connections", err, total, h.most, h.connections)
				}
			})
		})
	}
}

// A file whose request or answer breaks off, or that GitHub is too busy for, is asked for again, and the others are not. One
// that GitHub refuses, as it does one it does not have and everybody who asks too much, is asked for once.
func TestBrokenDownloads(t *testing.T) {
	broken := map[string]func(w http.ResponseWriter){
		"no answer": func(http.ResponseWriter) { panic(http.ErrAbortHandler) },
		"half an answer": func(w http.ResponseWriter) {
			io.WriteString(w, "art")
			w.(http.Flusher).Flush()
			panic(http.ErrAbortHandler)
		},
		"503": func(w http.ResponseWriter) { w.WriteHeader(503) },
		"429": func(w http.ResponseWriter) { w.WriteHeader(429) },
		"404": func(w http.ResponseWriter) { w.WriteHeader(404) },
	}
	for _, c := range []struct {
		what         string
		times, asked int
		whole        bool
	}{{"no answer", 1, 2, true}, {"half an answer", 1, 2, true}, {"half an answer", 2, 3, true}, {"503", 1, 2, true}, {"503", 99, 3, false}, {"429", 99, 1, false}, {"404", 99, 1, false}} {
		t.Run(fmt.Sprintf("%s, %d times", c.what, c.times), func(t *testing.T) {
			h := newArtworkHost(t, true, func(_ *artworkHost, w http.ResponseWriter, _ *http.Request, file string, nth int) bool {
				if file != "07.webp" || nth > c.times {
					return false
				}
				broken[c.what](w)
				return true
			})
			asked, total, err := h.fetch(t, 20)
			if (err == nil) != c.whole || asked["07.webp"] != c.asked || (c.whole && total != 19+c.asked) {
				t.Fatalf("%v: asked %v", err, asked)
			}
		})
	}
}

// Every connection ends at once, as when a router starts again or another network is joined. What has come stays, and no more
// is asked for again than was under way.
func TestCutConnections(t *testing.T) {
	for _, http2 := range []bool{true, false} {
		t.Run(fmt.Sprintf("HTTP/2 %t", http2), func(t *testing.T) {
			var cut sync.Once
			h := newArtworkHost(t, http2, func(h *artworkHost, _ http.ResponseWriter, r *http.Request, file string, _ int) bool {
				if file == "30.webp" {
					cut.Do(func() {
						go h.CloseClientConnections()
						<-r.Context().Done()
					})
				}
				return false
			})
			_, total, err := h.fetch(t, 60)
			h.count(func() {
				if err != nil || total <= 60 || total > 60+fetchWorkers || h.connections < 2 {
					t.Fatalf("%v: %d requests over %d connections", err, total, h.connections)
				}
			})
		})
	}
}

// A file that keeps coming may take longer than nothing at all may. One that stalls is asked for once more, and when it stalls
// again the user is told.
func TestSlowDownloads(t *testing.T) {
	for _, c := range []struct {
		what   string
		http2  bool
		stalls int
		asked  int
		whole  bool
	}{{"trickles", true, 0, 1, true}, {"stalls once", true, 1, 2, true}, {"stalls once over HTTP/1.1", false, 1, 2, true}, {"stalls each time", true, 99, 2, false}} {
		t.Run(c.what, func(t *testing.T) {
			h := newArtworkHost(t, c.http2, func(_ *artworkHost, w http.ResponseWriter, r *http.Request, file string, nth int) bool {
				if file != "07.webp" {
					return false
				}
				for _, letter := range "art 07.webp" {
					io.WriteString(w, string(letter))
					w.(http.Flusher).Flush()
					if nth <= c.stalls {
						<-r.Context().Done()
						return true
					}
					time.Sleep(patience / 8)
				}
				return true
			})
			asked, total, err := h.fetch(t, 20)
			if (err == nil) != c.whole || (err != nil && !errors.Is(err, os.ErrDeadlineExceeded)) || asked["07.webp"] != c.asked || total != 19+c.asked {
				t.Fatalf("%v: asked %v", err, asked)
			}
		})
	}
}

// The first failure is the answer: the last file that can be under way is refused, while one waits to be asked for again and all
// others stall. Nobody waits for those, none is asked for again, and no other file is asked for. (Over HTTP/1.1 a few can be: each
// connection that comes free is passed on to a file that waits for one, and some are before the download ends.)
func TestFirstFailure(t *testing.T) {
	defer func(before time.Duration) { patience = before }(patience)
	patience = 10 * time.Second
	for _, c := range []struct {
		http2 bool
		last  int
	}{{true, 17}, {false, 10}} {
		t.Run(fmt.Sprintf("HTTP/2 %t", c.http2), func(t *testing.T) {
			come := 0
			h := newArtworkHost(t, c.http2, func(h *artworkHost, w http.ResponseWriter, r *http.Request, _ string, _ int) bool {
				nth := 0
				h.count(func() { come++; nth = come })
				switch nth {
				case 1:
					return false
				case 2:
					w.WriteHeader(503)
				case c.last:
					w.WriteHeader(404)
				default:
					<-r.Context().Done()
				}
				return true
			})
			pauses[0] = time.Minute
			begun := time.Now()
			asked, total, err := h.fetch(t, 60)
			if took := time.Since(begun); err == nil || !strings.HasSuffix(err.Error(), "404") || total != len(asked) || (c.http2 && total != c.last) || took > patience {
				t.Fatalf("%v after %v: asked %v", err, took, asked)
			}
		})
	}
}

// A connection that nothing was asked over for a while is nearly given up. The next file is asked for over a new one, and may
// take as long as any other.
func TestIdleConnection(t *testing.T) {
	for _, http2 := range []bool{true, false} {
		t.Run(fmt.Sprintf("HTTP/2 %t", http2), func(t *testing.T) {
			h := newArtworkHost(t, http2, func(_ *artworkHost, _ http.ResponseWriter, _ *http.Request, _ string, nth int) bool {
				time.Sleep(time.Duration(nth-1) * patience / 2)
				return false
			})
			h.fetch(t, 1)
			time.Sleep(patience * 3 / 4)
			if asked, _, err := h.fetch(t, 1); err != nil || asked["00.webp"] != 2 {
				t.Fatalf("%v: asked %v", err, asked)
			}
		})
	}
}

// Where nobody answers at all the user is told after one wait: the other files are not asked for, and neither is GitHub's API
// after the listing.
func TestDeadLine(t *testing.T) {
	old := client.Transport
	t.Cleanup(func() { client.Transport = old })
	asked := 0
	client.Transport = serve(func(*http.Request) (*http.Response, error) {
		asked++
		return nil, &net.OpError{Op: "dial", Err: os.ErrDeadlineExceeded}
	})
	if err := fetchAll(strings.Repeat("1", 40), files(20), t.TempDir()); err == nil || asked != 1 {
		t.Errorf("a download: %v after %d requests", err, asked)
	}
	asked = 0
	if _, err := head("main"); err == nil || asked != 1 {
		t.Errorf("a refresh: %v after %d requests", err, asked)
	}
}
